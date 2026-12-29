using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRM;
using VRGame.SoftBody;
using VRGame.UI;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        public const string MhWitchRootDir = "Assets/GameCharacters/Milltina/Outfits/MhWitch";
        public const string MhWitchMatDir = MhWitchRootDir + "/Materials";
        public const string MhWitchMatSpecPath = MhWitchMatDir + "/mh_witch_mat_specs.json";
        public const string MhWitchFittedFbxPath = MhWitchRootDir + "/MhWitch_Milltina_Fitted_v01.fbx";
        public const string MhWitchSpringContainerName = "SpringBones_MhWitch";

        private struct MhWitchMeshSpec
        {
            public string srcMeshName;
            public string dstObjectName;
            public string[] matKeys;
        }

        private static readonly MhWitchMeshSpec[] MhWitchMeshes =
        {
            new MhWitchMeshSpec { srcMeshName = "H_bikini", dstObjectName = "MhWitch_Bikini", matKeys = new[] { "MhWitch_Black", "MhWitch_Accessory" } },
            new MhWitchMeshSpec { srcMeshName = "H_Cloak",  dstObjectName = "MhWitch_Cloak",  matKeys = new[] { "MhWitch_Cape",  "MhWitch_Accessory" } },
            new MhWitchMeshSpec { srcMeshName = "H_Hat",    dstObjectName = "MhWitch_Hat",    matKeys = new[] { "MhWitch_Hat1",  "MhWitch_Hat2", "MhWitch_Accessory" } },
            new MhWitchMeshSpec { srcMeshName = "H_Choker", dstObjectName = "MhWitch_Choker", matKeys = new[] { "MhWitch_Black" } },
            new MhWitchMeshSpec { srcMeshName = "H_Band",   dstObjectName = "MhWitch_Band",   matKeys = new[] { "MhWitch_Black", "MhWitch_Accessory" } },
            new MhWitchMeshSpec { srcMeshName = "H_strap",  dstObjectName = "MhWitch_Strap",  matKeys = new[] { "MhWitch_Black" } },
            new MhWitchMeshSpec { srcMeshName = "H_Shoes",  dstObjectName = "MhWitch_Shoes",  matKeys = new[] { "MhWitch_Black" } }
        };

        private static readonly (string srcRootName, string milltinaParentBoneName)[] MhWitchBoneAttachments =
        {
            ("MhWitch_HatBow_root",    "Head"),
            ("MhWitch_HatTip_root",    "Head"),
            ("MhWitch_Cape_root",      "Chest"),
            ("MhWitch_CapeChain_root", "Chest"),
            ("MhWitch_Bow_L_root",     "Hips"),
            ("MhWitch_Bow_R_root",     "Hips"),
            ("MhWitch_HipChain_root",  "Hips")
        };

        #region Graft MH_Witch Outfit to Milltina_Base.prefab

        public static void GraftMhWitchOutfitToMilltinaBaseBatch()
        {
            string basePrefabPath = GetArg("-basePrefab", "Assets/GameCharacters/Milltina/Milltina_Base.prefab");
            string fbxPath = GetArg("-fbxPath", MhWitchFittedFbxPath);
            try
            {
                string summary = GraftMhWitchOutfitToMilltinaBase(basePrefabPath, fbxPath);
                Debug.Log("RESULT_JSON:" + summary);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"MHWITCH_GRAFT_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        public static string GraftMhWitchOutfitToMilltinaBase(
            string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab",
            string fbxPath = MhWitchFittedFbxPath)
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var modelImp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (modelImp == null)
                throw new FileNotFoundException($"MH_Witch FBX not found at '{fbxPath}'.");

            bool modelDirty = false;
            if (!modelImp.importBlendShapes) { modelImp.importBlendShapes = true; modelDirty = true; }
            if (modelImp.importCameras) { modelImp.importCameras = false; modelDirty = true; }
            if (modelImp.importLights) { modelImp.importLights = false; modelDirty = true; }
            if (!modelImp.isReadable) { modelImp.isReadable = true; modelDirty = true; }
            if (modelImp.importBlendShapeNormals != ModelImporterNormals.Calculate)
            {
                modelImp.importBlendShapeNormals = ModelImporterNormals.Calculate;
                modelDirty = true;
            }
            if (modelDirty) modelImp.SaveAndReimport();

            var matsByName = BuildMhWitchMaterials(out int matsTotal, out int matsWithTex, out int errShaders);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbxAsset == null)
                throw new InvalidOperationException($"Failed to load MH_Witch FBX '{fbxPath}'.");

            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
            int graftedMeshes = 0;
            int graftedBoneTrees = 0;
            int createdSprings = 0;

            try
            {
                prefabRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                prefabRoot.transform.localScale = Vector3.one;

                var millBoneMap = new Dictionary<string, Transform>(StringComparer.Ordinal);
                var millBoneMapCI = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
                foreach (var t in prefabRoot.GetComponentsInChildren<Transform>(true))
                {
                    if (t == null) continue;
                    if (!millBoneMap.ContainsKey(t.name)) millBoneMap[t.name] = t;
                    if (!millBoneMapCI.ContainsKey(t.name)) millBoneMapCI[t.name] = t;
                }

                Transform secondaryRoot = prefabRoot.transform.Find("secondary");
                if (secondaryRoot == null)
                {
                    var secGo = new GameObject("secondary");
                    secGo.transform.SetParent(prefabRoot.transform, worldPositionStays: false);
                    secondaryRoot = secGo.transform;
                }

                // Idempotent cleanup of prior MH_Witch meshes, bone trees, and SpringBone containers
                for (int mi = 0; mi < MhWitchMeshes.Length; mi++)
                {
                    Transform existing = prefabRoot.transform.Find(MhWitchMeshes[mi].dstObjectName);
                    if (existing != null) UnityEngine.Object.DestroyImmediate(existing.gameObject);
                }
                for (int bi = 0; bi < MhWitchBoneAttachments.Length; bi++)
                {
                    string rootName = MhWitchBoneAttachments[bi].srcRootName;
                    if (millBoneMap.TryGetValue(rootName, out Transform oldRoot) && oldRoot != null)
                        UnityEngine.Object.DestroyImmediate(oldRoot.gameObject);
                }
                Transform oldSp = secondaryRoot.Find(MhWitchSpringContainerName);
                if (oldSp != null) UnityEngine.Object.DestroyImmediate(oldSp.gameObject);

                // Refresh bone maps after cleanup
                millBoneMap.Clear();
                millBoneMapCI.Clear();
                foreach (var t in prefabRoot.GetComponentsInChildren<Transform>(true))
                {
                    if (t == null) continue;
                    if (!millBoneMap.ContainsKey(t.name)) millBoneMap[t.name] = t;
                    if (!millBoneMapCI.ContainsKey(t.name)) millBoneMapCI[t.name] = t;
                }

                var outfitColliders = EnsureLunabelleBodyColliders(millBoneMapCI);

                GameObject srcInst = UnityEngine.Object.Instantiate(fbxAsset);
                srcInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                srcInst.transform.localScale = Vector3.one;

                try
                {
                    var srcBoneByName = new Dictionary<string, Transform>(StringComparer.Ordinal);
                    foreach (var t in srcInst.GetComponentsInChildren<Transform>(true))
                        if (t != null && !srcBoneByName.ContainsKey(t.name))
                            srcBoneByName[t.name] = t;

                    var srcToDstBones = new Dictionary<Transform, Transform>();
                    var dstMhByName = new Dictionary<string, Transform>(StringComparer.Ordinal);

                    // Graft custom MH_Witch bone trees under Milltina's exact parent bones
                    for (int ai = 0; ai < MhWitchBoneAttachments.Length; ai++)
                    {
                        var (srcRootName, parentBoneName) = MhWitchBoneAttachments[ai];
                        if (!srcBoneByName.TryGetValue(srcRootName, out Transform srcRoot) || srcRoot == null)
                            throw new InvalidOperationException($"Missing MH_Witch extra bone root '{srcRootName}' in FBX.");
                        if (!millBoneMap.TryGetValue(parentBoneName, out Transform dstParent) &&
                            !millBoneMapCI.TryGetValue(parentBoneName, out dstParent))
                            throw new InvalidOperationException($"Missing Milltina parent bone '{parentBoneName}' for '{srcRootName}'.");

                        Transform cloned = CloneBoneHierarchyPreservingWorldTransform(srcRoot, dstParent, srcToDstBones);
                        foreach (var ct in cloned.GetComponentsInChildren<Transform>(true))
                            if (ct != null && !dstMhByName.ContainsKey(ct.name))
                                dstMhByName[ct.name] = ct;
                        graftedBoneTrees++;
                    }

                    var smrByName = new Dictionary<string, SkinnedMeshRenderer>(StringComparer.OrdinalIgnoreCase);
                    foreach (var s in srcInst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (s != null && !smrByName.ContainsKey(s.gameObject.name))
                            smrByName[s.gameObject.name] = s;

                    for (int mi = 0; mi < MhWitchMeshes.Length; mi++)
                    {
                        MhWitchMeshSpec ms = MhWitchMeshes[mi];
                        if (!smrByName.TryGetValue(ms.srcMeshName, out SkinnedMeshRenderer srcSmr) || srcSmr.sharedMesh == null)
                            throw new InvalidOperationException($"Expected MH_Witch mesh '{ms.srcMeshName}' missing in '{fbxPath}'.");

                        var dstGo = new GameObject(ms.dstObjectName);
                        dstGo.transform.SetParent(prefabRoot.transform, worldPositionStays: false);
                        dstGo.transform.localPosition = Vector3.zero;
                        dstGo.transform.localRotation = Quaternion.identity;
                        dstGo.transform.localScale = Vector3.one;

                        var dstSmr = dstGo.AddComponent<SkinnedMeshRenderer>();
                        dstSmr.sharedMesh = srcSmr.sharedMesh;
                        dstSmr.localBounds = new Bounds(new Vector3(0f, 0.75f, 0f), new Vector3(1.4f, 1.8f, 1.4f));
                        dstSmr.quality = SkinQuality.Bone4;
                        dstSmr.updateWhenOffscreen = true;

                        if (srcSmr.rootBone != null && srcToDstBones.TryGetValue(srcSmr.rootBone, out Transform mappedRoot))
                            dstSmr.rootBone = mappedRoot;
                        else if (srcSmr.rootBone != null && millBoneMapCI.TryGetValue(srcSmr.rootBone.name, out Transform millRoot))
                            dstSmr.rootBone = millRoot;
                        else if (millBoneMapCI.TryGetValue("Hips", out Transform hipsT))
                            dstSmr.rootBone = hipsT;

                        Transform[] srcBones = srcSmr.bones;
                        var dstBones = new Transform[srcBones.Length];
                        int missingBones = 0;
                        for (int bi = 0; bi < srcBones.Length; bi++)
                        {
                            Transform sb = srcBones[bi];
                            if (sb == null) continue;
                            if (srcToDstBones.TryGetValue(sb, out Transform mapped))
                                dstBones[bi] = mapped;
                            else if (millBoneMap.TryGetValue(sb.name, out Transform exactMill))
                                dstBones[bi] = exactMill;
                            else if (millBoneMapCI.TryGetValue(sb.name, out Transform ciMill))
                                dstBones[bi] = ciMill;
                            else
                            {
                                missingBones++;
                                Debug.LogWarning($"MHWITCH_GRAFT_WARN: mesh={ms.dstObjectName} missingBone='{sb.name}'");
                                dstBones[bi] = dstSmr.rootBone;
                            }
                        }
                        if (missingBones > 0)
                            Debug.LogWarning($"MHWITCH_GRAFT_WARN: mesh={ms.dstObjectName} totalMissingBones={missingBones}");
                        dstSmr.bones = dstBones;

                        int subCount = srcSmr.sharedMesh.subMeshCount;
                        var dstMats = new Material[subCount];
                        for (int si = 0; si < subCount; si++)
                        {
                            string key = si < ms.matKeys.Length ? ms.matKeys[si] : ms.matKeys[0];
                            if (!matsByName.TryGetValue(key, out Material m) || m == null)
                                throw new InvalidOperationException($"Missing built MH_Witch material '{key}' for '{ms.dstObjectName}'.");
                            dstMats[si] = m;
                        }
                        dstSmr.sharedMaterials = dstMats;

                        dstGo.SetActive(false);
                        graftedMeshes++;
                    }

                    // Build calibrated VRMSpringBones for MH_Witch hat, cloak, hip bows, and chains (inactive until Preset 3)
                    var spGo = new GameObject(MhWitchSpringContainerName);
                    spGo.transform.SetParent(secondaryRoot, worldPositionStays: false);

                    createdSprings += AddOutfitSpringBone(spGo, "MhWitch_HatTip", dstMhByName,
                        new[] { "MhWitch_HatTip_01" },
                        stiffness: 1.35f, drag: 0.48f, gravity: 0.08f, hitRadius: 0.006f,
                        outfitColliders.headOnly, startEnabled: true);

                    createdSprings += AddOutfitSpringBone(spGo, "MhWitch_HatBow", dstMhByName,
                        new[] { "MhWitch_HatBow_A01", "MhWitch_HatBow_B01" },
                        stiffness: 1.45f, drag: 0.48f, gravity: 0.05f, hitRadius: 0.005f,
                        outfitColliders.headOnly, startEnabled: true);

                    createdSprings += AddOutfitSpringBone(spGo, "MhWitch_Cape", dstMhByName,
                        new[]
                        {
                            "MhWitch_Cape_R2_01", "MhWitch_Cape_R1_01", "MhWitch_Cape_C_01",
                            "MhWitch_Cape_L1_01", "MhWitch_Cape_L2_01"
                        },
                        stiffness: 1.05f, drag: 0.52f, gravity: 0.14f, hitRadius: 0.012f,
                        outfitColliders.torsoAndHips, startEnabled: true);

                    createdSprings += AddOutfitSpringBone(spGo, "MhWitch_HipBows", dstMhByName,
                        new[]
                        {
                            "MhWitch_Bow_L_A01", "MhWitch_Bow_L_B01",
                            "MhWitch_Bow_R_A01", "MhWitch_Bow_R_B01"
                        },
                        stiffness: 1.40f, drag: 0.50f, gravity: 0.06f, hitRadius: 0.006f,
                        outfitColliders.hipsAndLegs, startEnabled: true);

                    createdSprings += AddOutfitSpringBone(spGo, "MhWitch_Chains", dstMhByName,
                        new[] { "MhWitch_CapeChain_01", "MhWitch_Chain_F", "MhWitch_Chain_BL", "MhWitch_Chain_BR" },
                        stiffness: 1.25f, drag: 0.55f, gravity: 0.04f, hitRadius: 0.004f,
                        Array.Empty<VRMSpringBoneColliderGroup>(), startEnabled: true);

                    spGo.SetActive(false);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(srcInst);
                }

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                Debug.Log($"MHWITCH_GRAFT_DIAG: meshes={graftedMeshes}/{MhWitchMeshes.Length} boneTrees={graftedBoneTrees}/{MhWitchBoneAttachments.Length} springs={createdSprings} matsWithTex={matsWithTex}/{matsTotal} errShaders={errShaders}");

                return "{" +
                    "\"ok\":true," +
                    $"\"meshes\":{graftedMeshes}," +
                    $"\"boneTrees\":{graftedBoneTrees}," +
                    $"\"springs\":{createdSprings}," +
                    $"\"matsTotal\":{matsTotal}," +
                    $"\"matsWithTex\":{matsWithTex}," +
                    $"\"errShaders\":{errShaders}" +
                    "}";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        private static Dictionary<string, Material> BuildMhWitchMaterials(
            out int matsTotal, out int matsWithTex, out int errShaders)
        {
            matsTotal = 0;
            matsWithTex = 0;
            errShaders = 0;

            string specFullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", MhWitchMatSpecPath));
            if (!File.Exists(specFullPath))
                throw new FileNotFoundException($"MH_Witch material spec JSON not found: '{specFullPath}'.");

            string jsonText = File.ReadAllText(specFullPath, Encoding.UTF8);
            var specFile = JsonUtility.FromJson<LunabelleMatSpecsFile>(jsonText);
            if (specFile == null || specFile.materials == null || specFile.materials.Length == 0)
                throw new InvalidOperationException("Failed to parse mh_witch_mat_specs.json.");

            EnsureAssetFolder(MhWitchMatDir);

            Material templateOpaque = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameCharacters/Milltina/Materials/Milltina_Costume_Black.mat");
            Material templateTrans = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameCharacters/Milltina/Materials/Milltina_Hair_Alpha.mat");
            Shader shOpaque = Shader.Find("Hidden/lilSSRT/RTAO/OpaqueOutline") ?? (templateOpaque != null ? templateOpaque.shader : Shader.Find("lilToon"));
            Shader shGpzOpaque = Shader.Find("Hidden/GPZ_lilSSRT/OpaqueOutline") ?? shOpaque;
            Shader shTrans = Shader.Find("Hidden/lilSSRT/TransparentOutline") ?? (templateTrans != null ? templateTrans.shader : Shader.Find("Hidden/lilToonTransparent"));

            var rtPosX = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/+X.renderTexture");
            var rtNegX = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-X.renderTexture");
            var rtPosZ = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/+Z.renderTexture");
            var rtNegZ = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-Z.renderTexture");
            var rtNegY = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-Y.renderTexture");

            // Configure TextureImporters cleanly
            var configuredTex = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < specFile.materials.Length; i++)
            {
                var entry = specFile.materials[i];
                if (entry.textures == null) continue;
                for (int ti = 0; ti < entry.textures.Length; ti++)
                {
                    var ts = entry.textures[ti];
                    if (string.IsNullOrEmpty(ts.assetPath) || !ts.assetPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) continue;
                    if (configuredTex.Contains(ts.assetPath)) continue;
                    configuredTex.Add(ts.assetPath);
                    var imp = AssetImporter.GetAtPath(ts.assetPath) as TextureImporter;
                    if (imp == null) continue;
                    bool dirty = false;
                    var targetType = ts.isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                    if (imp.textureType != targetType) { imp.textureType = targetType; dirty = true; }
                    bool targetSrgb = !ts.isLinear;
                    if (imp.sRGBTexture != targetSrgb) { imp.sRGBTexture = targetSrgb; dirty = true; }
                    if (imp.maxTextureSize < 2048) { imp.maxTextureSize = 2048; dirty = true; }
                    if (imp.textureCompression != TextureImporterCompression.CompressedHQ)
                    {
                        imp.textureCompression = TextureImporterCompression.CompressedHQ;
                        dirty = true;
                    }
                    if (dirty) imp.SaveAndReimport();
                }
            }

            var result = new Dictionary<string, Material>(StringComparer.Ordinal);
            Color clothAoTint = new Color(0.24f, 0.22f, 0.28f, 1f);

            string[] clearTexProps =
            {
                "_MainTex", "_BaseMap", "_BaseColorMap", "_BumpMap", "_Bump2ndMap",
                "_Main2ndTex", "_Main2ndBlendMask", "_Main3rdTex", "_Main3rdBlendMask",
                "_MainColorAdjustMask", "_AlphaMask", "_ShadowBorderMask", "_ShadowStrengthMask",
                "_MatCapTex", "_MatCapBlendMask", "_MatCap2ndTex", "_MatCap2ndBlendMask",
                "_RimColorTex", "_RimShadeMask", "_ReflectionColorTex", "_SmoothnessTex",
                "_MetallicGlossMap", "_OutlineTex", "_OutlineWidthMask"
            };

            for (int i = 0; i < specFile.materials.Length; i++)
            {
                var entry = specFile.materials[i];
                bool isTrans = string.Equals(entry.shaderKind, "transparent", StringComparison.OrdinalIgnoreCase);
                bool useGpzCloth = !isTrans && string.Equals(entry.name, "MhWitch_Black", StringComparison.OrdinalIgnoreCase);
                Shader targetShader = useGpzCloth ? shGpzOpaque : (isTrans ? shTrans : shOpaque);

                string matPath = $"{MhWitchMatDir}/{entry.name}.mat";
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null)
                {
                    mat = (isTrans && templateTrans != null)
                        ? new Material(templateTrans)
                        : (templateOpaque != null ? new Material(templateOpaque) : new Material(targetShader));
                    mat.name = entry.name;
                    AssetDatabase.CreateAsset(mat, matPath);
                }

                if (templateOpaque != null)
                    mat.CopyPropertiesFromMaterial(isTrans && templateTrans != null ? templateTrans : templateOpaque);
                mat.shader = targetShader;
                mat.name = entry.name;

                for (int ci = 0; ci < clearTexProps.Length; ci++)
                    if (mat.HasProperty(clearTexProps[ci])) mat.SetTexture(clearTexProps[ci], null);

                if (entry.floatList != null)
                {
                    for (int fi = 0; fi < entry.floatList.Length; fi++)
                    {
                        var fp = entry.floatList[fi];
                        if (fp.key.StartsWith("_LilSSRT", StringComparison.Ordinal) ||
                            fp.key.StartsWith("_FakeBounce", StringComparison.Ordinal) ||
                            string.Equals(fp.key, "_SrcBlend", StringComparison.Ordinal) ||
                            string.Equals(fp.key, "_DstBlend", StringComparison.Ordinal) ||
                            string.Equals(fp.key, "_ZWrite", StringComparison.Ordinal))
                            continue;
                        if (mat.HasProperty(fp.key))
                            mat.SetFloat(fp.key, fp.value);
                    }
                }
                if (entry.colorList != null)
                {
                    for (int ci = 0; ci < entry.colorList.Length; ci++)
                    {
                        var cp = entry.colorList[ci];
                        if (mat.HasProperty(cp.key))
                            mat.SetColor(cp.key, new Color(cp.r, cp.g, cp.b, cp.a));
                    }
                }
                if (entry.textures != null)
                {
                    for (int ti = 0; ti < entry.textures.Length; ti++)
                    {
                        var ts = entry.textures[ti];
                        Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(ts.assetPath);
                        if (tex != null && mat.HasProperty(ts.prop))
                        {
                            mat.SetTexture(ts.prop, tex);
                            if (ts.scale != null && ts.scale.Length == 2)
                                mat.SetTextureScale(ts.prop, new Vector2(ts.scale[0], ts.scale[1]));
                            if (ts.offset != null && ts.offset.Length == 2)
                                mat.SetTextureOffset(ts.prop, new Vector2(ts.offset[0], ts.offset[1]));
                        }
                    }
                }

                if (mat.HasProperty("_OutlineWidth"))
                    mat.SetFloat("_OutlineWidth", Mathf.Min(mat.GetFloat("_OutlineWidth"), 0.045f));

                // Unified Milltina lilSSRT lighting spec (RTAO ON for Opaque, OFF for Transparent for RTX 50 safety)
                bool enableRtao = !isTrans;
                if (mat.HasProperty("_LilSSRTAO")) mat.SetFloat("_LilSSRTAO", enableRtao ? 1f : 0f);
                if (mat.HasProperty("_LilSSRTAOAlgorithm")) mat.SetFloat("_LilSSRTAOAlgorithm", 0f);
                if (mat.HasProperty("_LilSSRTAOQuality")) mat.SetFloat("_LilSSRTAOQuality", 2f);
                if (mat.HasProperty("_LilSSRTAOStrength")) mat.SetFloat("_LilSSRTAOStrength", enableRtao ? 0.72f : 0f);
                if (mat.HasProperty("_LilSSRTAORadius")) mat.SetFloat("_LilSSRTAORadius", 0.010f);
                if (mat.HasProperty("_LilSSRTAODenoise")) mat.SetFloat("_LilSSRTAODenoise", 1f);
                if (mat.HasProperty("_LilSSRTAOSampleJitter")) mat.SetFloat("_LilSSRTAOSampleJitter", 0.12f);
                if (mat.HasProperty("_LilSSRTAOSingleColor")) mat.SetColor("_LilSSRTAOSingleColor", clothAoTint);
                if (mat.HasProperty("_LilSSRTAOColor")) mat.SetColor("_LilSSRTAOColor", clothAoTint);

                if (mat.HasProperty("_FakeBounceLight")) mat.SetFloat("_FakeBounceLight", 1f);
                if (mat.HasProperty("_FakeBouncePreventBlowout")) mat.SetFloat("_FakeBouncePreventBlowout", 1f);
                if (mat.HasProperty("_FakeBounceStrength")) mat.SetFloat("_FakeBounceStrength", 0.42f);
                if (mat.HasProperty("_FakeBounceBlur")) mat.SetFloat("_FakeBounceBlur", 2.0f);
                if (mat.HasProperty("_FakeBouncePower")) mat.SetFloat("_FakeBouncePower", 1.5f);
                if (mat.HasProperty("_FakeBounceNormalBlend")) mat.SetFloat("_FakeBounceNormalBlend", 0.5f);
                if (mat.HasProperty("_FakeBounceTexRight")) mat.SetTexture("_FakeBounceTexRight", rtPosX);
                if (mat.HasProperty("_FakeBounceTexLeft")) mat.SetTexture("_FakeBounceTexLeft", rtNegX);
                if (mat.HasProperty("_FakeBounceTexFront")) mat.SetTexture("_FakeBounceTexFront", rtPosZ);
                if (mat.HasProperty("_FakeBounceTexBack")) mat.SetTexture("_FakeBounceTexBack", rtNegZ);
                if (mat.HasProperty("_FakeBounceTexDown")) mat.SetTexture("_FakeBounceTexDown", rtNegY);

                SetMaterialKeyword(mat, "LILSSRT_EVAL_VERTEX", false);
                SetMaterialKeyword(mat, "LILSSRT_DYN_VERTEX_ONLY", false);
                SetMaterialKeyword(mat, "LILSSRT_DYN_ADAPTIVE_ONLY", false);
                SetMaterialKeyword(mat, "LILSSRT_DYN_RTAO_ONLY", enableRtao);
                SetMaterialKeyword(mat, "LILSSRT_DYN_GTAO_ONLY", false);
                SetMaterialKeyword(mat, "LILSSRT_DYN_PATCH_ONLY", false);
                SetMaterialKeyword(mat, "LILSSRT_AO_MASK", false);
                SetMaterialKeyword(mat, "LILSSRT_FAKE_BOUNCE", true);
                SetMaterialKeyword(mat, "LILSSRT_AO_DEBUG", false);

                if (useGpzCloth)
                {
                    if (mat.HasProperty("_GPZ_DentEnable")) mat.SetFloat("_GPZ_DentEnable", 0f);
                    if (mat.HasProperty("_GPZ_DentOn")) mat.SetFloat("_GPZ_DentOn", 0f);
                    if (mat.HasProperty("_GPZ_TouchEnable")) mat.SetFloat("_GPZ_TouchEnable", 0f);
                    if (mat.HasProperty("_GPZ_OccEnable")) mat.SetFloat("_GPZ_OccEnable", 0f);
                    if (mat.HasProperty("_GPZ_AOEnable")) mat.SetFloat("_GPZ_AOEnable", 0f);
                    if (mat.HasProperty("_GPZ_CSEnable")) mat.SetFloat("_GPZ_CSEnable", 0f);
                    if (mat.HasProperty("_GPZ_SquishEnable")) mat.SetFloat("_GPZ_SquishEnable", 0f);
                    if (mat.HasProperty("_GPZ_RodEnable")) mat.SetFloat("_GPZ_RodEnable", 0f);
                    if (mat.HasProperty("_GPZ_RealEnable")) mat.SetFloat("_GPZ_RealEnable", 0f);
                    if (mat.HasProperty("_GPZ_Mask")) mat.SetTexture("_GPZ_Mask", null);
                    if (mat.HasProperty("_GPZ_ShadowMask")) mat.SetTexture("_GPZ_ShadowMask", null);
                    SetMaterialKeyword(mat, "GPZ_NO_LIGHT", true);
                }

                EditorUtility.SetDirty(mat);
                result[entry.name] = mat;

                matsTotal++;
                bool hasAnyTex = (mat.HasProperty("_MainTex") && mat.GetTexture("_MainTex") != null) ||
                                 (mat.HasProperty("_MatCapTex") && mat.GetTexture("_MatCapTex") != null);
                if (hasAnyTex) matsWithTex++;
                if (mat.shader == null || mat.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
                    errShaders++;
            }

            return result;
        }

        #endregion

        #region Runtime 3-Variant MH_Witch Diagnosis & Preview Capture

        public static void DiagnoseMhWitchThreeVariantsBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            try
            {
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                if (menuCtrl == null || menuCtrl.TargetAnimator == null)
                    throw new InvalidOperationException("SettingsMenuController or TargetAnimator missing in playable scene.");

                GameObject charGo = menuCtrl.TargetAnimator.gameObject;
                var app = menuCtrl.CharacterAppearance ?? menuCtrl.GetComponent<CharacterAppearanceController>();
                if (app == null)
                    throw new InvalidOperationException("CharacterAppearanceController missing.");

                menuCtrl.InitializeState();
                app.BindCharacter(charGo);

                // 1) Boot Default integrity (Preset 0 active, >=4 outfit presets populated, all MhWitch_* OFF)
                bool bootDefaultOk = app.ActiveOutfitPresetIndex == 0 && app.PopulatedOutfitPresetCount >= 4;
                var mhSmrs = new List<SkinnedMeshRenderer>(8);
                SkinnedMeshRenderer bodySmr = null;
                foreach (var smr in charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == null) continue;
                    if (string.Equals(smr.gameObject.name, "Milltina_body", StringComparison.OrdinalIgnoreCase))
                        bodySmr = smr;
                    if (smr.gameObject.name.StartsWith("MhWitch_", StringComparison.OrdinalIgnoreCase))
                    {
                        mhSmrs.Add(smr);
                        if (smr.gameObject.activeSelf) bootDefaultOk = false;
                    }
                }

                // 2) Switch to Preset 3 (ウィッチ)
                app.SelectOutfitPreset(3);
                var bikiniGo = charGo.transform.Find("MhWitch_Bikini")?.gameObject;
                var cloakGo = charGo.transform.Find("MhWitch_Cloak")?.gameObject;
                var hatGo = charGo.transform.Find("MhWitch_Hat")?.gameObject;
                var shoesGo = charGo.transform.Find("MhWitch_Shoes")?.gameObject;

                int heel1Idx = bodySmr != null && bodySmr.sharedMesh != null ? bodySmr.sharedMesh.GetBlendShapeIndex("Foot_heel") : -1;
                int heel2Idx = bodySmr != null && bodySmr.sharedMesh != null ? bodySmr.sharedMesh.GetBlendShapeIndex("Foot_heel2") : -1;
                int pantyIdx = bodySmr != null && bodySmr.sharedMesh != null ? bodySmr.sharedMesh.GetBlendShapeIndex("Panty_squeeze") : -1;
                int garterIdx = bodySmr != null && bodySmr.sharedMesh != null ? bodySmr.sharedMesh.GetBlendShapeIndex("Garters_squeeze") : -1;

                bool mhSwitchOk =
                    app.ActiveOutfitPresetIndex == 3 &&
                    app.IsOutfitPartEnabledById("tops") &&
                    app.IsOutfitPartEnabledById("cape") &&
                    app.IsOutfitPartEnabledById("hat") &&
                    app.IsOutfitPartEnabledById("choker") &&
                    app.IsOutfitPartEnabledById("cuffs") &&
                    app.IsOutfitPartEnabledById("belt") &&
                    app.IsOutfitPartEnabledById("shoes") &&
                    bikiniGo != null && bikiniGo.activeSelf &&
                    cloakGo != null && cloakGo.activeSelf &&
                    hatGo != null && hatGo.activeSelf &&
                    shoesGo != null && shoesGo.activeSelf &&
                    (heel1Idx < 0 || bodySmr.GetBlendShapeWeight(heel1Idx) < 0.5f) &&
                    (heel2Idx < 0 || bodySmr.GetBlendShapeWeight(heel2Idx) < 0.5f) &&
                    pantyIdx >= 0 && bodySmr.GetBlendShapeWeight(pantyIdx) > 99f &&
                    garterIdx >= 0 && bodySmr.GetBlendShapeWeight(garterIdx) > 99f;

                // Verify Kneel B exception for MH_Witch: tops remains selectable, toggles cleanly, and drives 3-variant outward-shift BlendShapes!
                var bikiniSmrScene = bikiniGo != null ? bikiniGo.GetComponent<SkinnedMeshRenderer>() : null;
                int kbShiftIdx0 = bikiniSmrScene != null && bikiniSmrScene.sharedMesh != null ? bikiniSmrScene.sharedMesh.GetBlendShapeIndex("KneelB_Shift_Cow0") : -1;
                int kbShiftIdx1 = bikiniSmrScene != null && bikiniSmrScene.sharedMesh != null ? bikiniSmrScene.sharedMesh.GetBlendShapeIndex("KneelB_Shift_Cow100") : -1;
                int kbShiftIdx2 = bikiniSmrScene != null && bikiniSmrScene.sharedMesh != null ? bikiniSmrScene.sharedMesh.GetBlendShapeIndex("KneelB_Shift_PlusXL") : -1;
                int expectedShiftIdx = app.ActiveBodyVariantIndex == 0 ? kbShiftIdx0 : (app.ActiveBodyVariantIndex == 1 ? kbShiftIdx1 : kbShiftIdx2);

                app.SetSceneTopsForcedOff(true);
                bool kbShiftOnActive = expectedShiftIdx >= 0 && bikiniSmrScene.GetBlendShapeWeight(expectedShiftIdx) > 99f;
                bool kbToggleOffOk = !app.ToggleOutfitPartById("tops") && !app.IsOutfitPartEnabledById("tops") && bikiniGo != null && !bikiniGo.activeSelf;
                bool kbToggleOnOk = app.ToggleOutfitPartById("tops") && app.IsOutfitPartEnabledById("tops") && bikiniGo != null && bikiniGo.activeSelf &&
                                    expectedShiftIdx >= 0 && bikiniSmrScene.GetBlendShapeWeight(expectedShiftIdx) > 99f;
                bool kneelBLockOk =
                    app.IsTopsForcedOffByScene &&
                    !app.IsOutfitPartLockedDisabled("tops") &&
                    kbShiftIdx0 >= 0 && kbShiftIdx1 >= 0 && kbShiftIdx2 >= 0 &&
                    kbShiftOnActive && kbToggleOffOk && kbToggleOnOk &&
                    cloakGo != null && cloakGo.activeSelf &&
                    hatGo != null && hatGo.activeSelf;
                app.SetSceneTopsForcedOff(false);
                bool kbShiftCleared = bikiniSmrScene != null &&
                                      (kbShiftIdx0 < 0 || bikiniSmrScene.GetBlendShapeWeight(kbShiftIdx0) < 0.5f) &&
                                      (kbShiftIdx1 < 0 || bikiniSmrScene.GetBlendShapeWeight(kbShiftIdx1) < 0.5f) &&
                                      (kbShiftIdx2 < 0 || bikiniSmrScene.GetBlendShapeWeight(kbShiftIdx2) < 0.5f);
                bool kneelBRestoreOk =
                    !app.IsTopsForcedOffByScene &&
                    app.IsOutfitPartEnabledById("tops") &&
                    bikiniGo != null && bikiniGo.activeSelf &&
                    kbShiftCleared;

                // Material/shader completeness across active MH_Witch renderers
                int matsChecked = 0, matsWithTex = 0, errShaders = 0;
                foreach (var smr in mhSmrs)
                {
                    if (!smr.gameObject.activeInHierarchy) continue;
                    var mats = smr.sharedMaterials;
                    for (int mi = 0; mi < mats.Length; mi++)
                    {
                        Material m = mats[mi];
                        matsChecked++;
                        if (m == null || m.shader == null || m.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
                            errShaders++;
                        else if ((m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null) ||
                                 (m.HasProperty("_MatCapTex") && m.GetTexture("_MatCapTex") != null))
                            matsWithTex++;
                    }
                }

                // 3) Quantitative 3-variant upright standing fit + live SoftBody sag/bounce audit
                GameObject basePrefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/Milltina/Milltina_Base.prefab");
                if (basePrefabAsset == null)
                    throw new FileNotFoundException("Missing Assets/GameCharacters/Milltina/Milltina_Base.prefab");

                GameObject standingInst = UnityEngine.Object.Instantiate(basePrefabAsset);
                standingInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                standingInst.transform.localScale = Vector3.one;
                int totalFitChecksPassed = 0;
                string[] vNames = { "Cow0", "Cow100", "PlusXL" };
                string[] fitBsNames = { "Fit_Cow0", "Fit_Cow100", "Fit_PlusXL" };
                var variantSummaries = new List<string>(3);

                try
                {
                    var stAnim = standingInst.GetComponentInChildren<Animator>(true);
                    if (stAnim != null) stAnim.enabled = false;

                    app.BindCharacter(standingInst);
                    app.SelectOutfitPreset(3);

                    var stMhSmrs = new List<SkinnedMeshRenderer>(8);
                    SkinnedMeshRenderer stBodySmr = null;
                    foreach (var s in standingInst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (s == null) continue;
                        if (string.Equals(s.gameObject.name, "Milltina_body", StringComparison.OrdinalIgnoreCase)) stBodySmr = s;
                        if (s.gameObject.name.StartsWith("MhWitch_", StringComparison.OrdinalIgnoreCase)) stMhSmrs.Add(s);
                    }

                    var stSoftBody = standingInst.GetComponentInChildren<SoftBodyBreastController>(true);
                    var bikiniSmr = FindSmr(stMhSmrs, "MhWitch_Bikini");
                    var cloakSmr = FindSmr(stMhSmrs, "MhWitch_Cloak");

                    for (int vi = 0; vi < 3; vi++)
                    {
                        app.SelectBodyVariant(vi, allowBlackout: false);

                        int fitActiveCount = 0;
                        foreach (var msmr in stMhSmrs)
                        {
                            if (msmr.sharedMesh == null) continue;
                            int idx = msmr.sharedMesh.GetBlendShapeIndex(fitBsNames[vi]);
                            if (idx >= 0 && msmr.GetBlendShapeWeight(idx) > 99f)
                                fitActiveCount++;
                        }

                        float bodyChestMaxZ = MeasureSmrChestFrontMaxZ(standingInst.transform, stBodySmr, 0.72f, 0.96f);
                        float suitChestMaxZ = MeasureSmrChestFrontMaxZ(standingInst.transform, bikiniSmr, 0.72f, 0.96f);
                        float suitClearMm = (suitChestMaxZ - bodyChestMaxZ) * 1000f;
                        float staticExtPenMm = MeasureMhWitchBustPenMm(standingInst.transform, stBodySmr, bikiniSmr);
                        float cloakPenMm = MeasureMhWitchBustPenMm(standingInst.transform, stBodySmr, cloakSmr);

                        float runtimeSagPenMm = 0f;
                        float runtimeBouncePenMm = 0f;
                        float runtimeBounceUpPenMm = 0f;
                        if (stSoftBody != null)
                        {
                            for (int step = 0; step < 90; step++)
                                stSoftBody.StepSoftBody(1f / 60f);
                            runtimeSagPenMm = MeasureMhWitchBustPenMm(standingInst.transform, stBodySmr, bikiniSmr);

                            if (stSoftBody.breastLeft != null && stSoftBody.breastRight != null)
                            {
                                Vector3 pL = stSoftBody.breastLeft.localPosition;
                                Vector3 pR = stSoftBody.breastRight.localPosition;
                                Quaternion rL = stSoftBody.breastLeft.localRotation;
                                Quaternion rR = stSoftBody.breastRight.localRotation;

                                // Strong downward bounce (+10deg droop & -12mm drop on top of gravity sag)
                                stSoftBody.breastLeft.localPosition = pL + new Vector3(0f, -0.012f, 0f);
                                stSoftBody.breastRight.localPosition = pR + new Vector3(0f, -0.012f, 0f);
                                stSoftBody.breastLeft.localRotation = Quaternion.Euler(10f, 0f, 0f) * rL;
                                stSoftBody.breastRight.localRotation = Quaternion.Euler(10f, 0f, 0f) * rR;
                                runtimeBouncePenMm = MeasureMhWitchBustPenMm(standingInst.transform, stBodySmr, bikiniSmr);

                                // Strong upward bounce (-12deg lift & +10mm rise)
                                stSoftBody.breastLeft.localPosition = pL + new Vector3(0f, +0.010f, 0f);
                                stSoftBody.breastRight.localPosition = pR + new Vector3(0f, +0.010f, 0f);
                                stSoftBody.breastLeft.localRotation = Quaternion.Euler(-12f, 0f, 0f) * rL;
                                stSoftBody.breastRight.localRotation = Quaternion.Euler(-12f, 0f, 0f) * rR;
                                runtimeBounceUpPenMm = MeasureMhWitchBustPenMm(standingInst.transform, stBodySmr, bikiniSmr);

                                stSoftBody.breastLeft.localPosition = pL;
                                stSoftBody.breastRight.localPosition = pR;
                                stSoftBody.breastLeft.localRotation = rL;
                                stSoftBody.breastRight.localRotation = rR;
                            }
                        }

                        bool vOk = fitActiveCount >= 1 && bodyChestMaxZ > 0.10f &&
                                   suitClearMm >= 1.5f && suitClearMm <= 12.0f &&
                                   staticExtPenMm <= 1.5f && cloakPenMm <= 1.0f &&
                                   runtimeSagPenMm <= 2.5f && runtimeBouncePenMm <= 2.5f && runtimeBounceUpPenMm <= 2.5f;
                        if (vOk) totalFitChecksPassed++;

                        Debug.Log(
                            $"MHWITCH_FIT_DIAG: variant={vNames[vi]} fitBsActive={fitActiveCount} " +
                            $"bodyMaxZ={bodyChestMaxZ:F4} suitMaxZ={suitChestMaxZ:F4} (clear={suitClearMm:+0.00;-0.00}mm, " +
                            $"extPen={staticExtPenMm:F2}mm, cloakPen={cloakPenMm:F2}mm, " +
                            $"runtimeSagPen={runtimeSagPenMm:F2}mm, bounceDownPen={runtimeBouncePenMm:F2}mm, bounceUpPen={runtimeBounceUpPenMm:F2}mm) ok={vOk}");

                        variantSummaries.Add(
                            $"{{\"variant\":\"{vNames[vi]}\",\"fitBsActive\":{fitActiveCount}," +
                            $"\"bodyMaxZ\":{bodyChestMaxZ.ToString("F4", CultureInfo.InvariantCulture)}," +
                            $"\"suitMaxZ\":{suitChestMaxZ.ToString("F4", CultureInfo.InvariantCulture)}," +
                            $"\"suitClearMm\":{suitClearMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"clothMaxPenMm\":{staticExtPenMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"cloakPenMm\":{cloakPenMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"runtimeSagPenMm\":{runtimeSagPenMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"runtimeBouncePenMm\":{runtimeBouncePenMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"runtimeBounceUpPenMm\":{runtimeBounceUpPenMm.ToString("F2", CultureInfo.InvariantCulture)},\"ok\":{(vOk ? "true" : "false")}}}");
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(standingInst);
                }

                // 4) Verify switching to Preset 1 (Lunabelle heels) restores Foot_heel=100, and switching back to Preset 0 leaves 0 leaked MhWitch meshes
                app.BindCharacter(charGo);
                app.SelectOutfitPreset(1);
                bool heelHeelOutfitOk = heel1Idx < 0 || bodySmr.GetBlendShapeWeight(heel1Idx) > 99f;
                app.SelectOutfitPreset(0);
                int leakedMeshes = 0;
                foreach (var smr in mhSmrs)
                    if (smr.gameObject.activeSelf) leakedMeshes++;
                float expectedDefHeel = app.IsOutfitPartEnabledById("shoes") ? 100f : 0f;
                bool heelRestoredOk = heelHeelOutfitOk && (heel1Idx < 0 || Mathf.Abs(bodySmr.GetBlendShapeWeight(heel1Idx) - expectedDefHeel) < 1f);

                bool allOk = bootDefaultOk && mhSwitchOk && kneelBLockOk && kneelBRestoreOk &&
                             errShaders == 0 && matsWithTex == matsChecked && matsChecked >= 11 &&
                             totalFitChecksPassed == 3 && leakedMeshes == 0 && heelRestoredOk;

                Debug.Log(
                    $"MHWITCH_STATE_DIAG: bootDefaultOk={bootDefaultOk} mhSwitchOk={mhSwitchOk} " +
                    $"kneelBLockOk={kneelBLockOk} kneelBRestoreOk={kneelBRestoreOk} heelRestoredOk={heelRestoredOk} " +
                    $"leakedMeshes={leakedMeshes} matsWithTex={matsWithTex}/{matsChecked} errShaders={errShaders}");

                Debug.Log(
                    "RESULT_JSON:{" +
                    $"\"ok\":{(allOk ? "true" : "false")}," +
                    $"\"bootDefaultOk\":{(bootDefaultOk ? "true" : "false")}," +
                    $"\"mhSwitchOk\":{(mhSwitchOk ? "true" : "false")}," +
                    $"\"kneelBLockOk\":{(kneelBLockOk && kneelBRestoreOk ? "true" : "false")}," +
                    $"\"heelRestoredOk\":{(heelRestoredOk ? "true" : "false")}," +
                    $"\"leakedMeshes\":{leakedMeshes}," +
                    $"\"matsWithTex\":{matsWithTex},\"matsTotal\":{matsChecked},\"errShaders\":{errShaders}," +
                    $"\"fitChecksPassed\":{totalFitChecksPassed},\"variants\":[{string.Join(",", variantSummaries)}]" +
                    "}");

                EditorApplication.Exit(allOk ? 0 : 1);
            }
            catch (Exception ex)
            {
                Debug.LogError($"MHWITCH_DIAG_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static float MeasureMhWitchBustPenMm(
            Transform charRoot,
            SkinnedMeshRenderer bodySmr,
            SkinnedMeshRenderer clothSmr)
        {
            if (bodySmr == null || clothSmr == null) return 999f;

            var bodyMesh = new Mesh();
            var clothMesh = new Mesh();
            try
            {
                bodySmr.forceMatrixRecalculationPerRender = true;
                clothSmr.forceMatrixRecalculationPerRender = true;
                bodySmr.BakeMesh(bodyMesh, useScale: true);
                clothSmr.BakeMesh(clothMesh, useScale: true);
                Matrix4x4 bToW = Matrix4x4.TRS(bodySmr.transform.position, bodySmr.transform.rotation, Vector3.one);
                Matrix4x4 cToW = Matrix4x4.TRS(clothSmr.transform.position, clothSmr.transform.rotation, Vector3.one);

                Vector3[] bvRaw = bodyMesh.vertices;
                var bv = new Vector3[bvRaw.Length];
                for (int i = 0; i < bvRaw.Length; i++)
                    bv[i] = charRoot.InverseTransformPoint(bToW.MultiplyPoint3x4(bvRaw[i]));

                // Track front-most Z per (x,y) cell so Milltina_body's hidden ribcage wall behind the breasts is excluded
                var frontZ = new Dictionary<long, float>(256);
                for (int i = 0; i < bv.Length; i++)
                {
                    Vector3 p = bv[i];
                    if (p.y >= 0.72f && p.y <= 0.96f && Mathf.Abs(p.x) <= 0.16f && p.z > 0f)
                    {
                        long key = ((long)(Mathf.RoundToInt(p.x / 0.015f) + 1000) << 20) | (long)(Mathf.RoundToInt(p.y / 0.015f) + 1000);
                        if (!frontZ.TryGetValue(key, out float cur) || p.z > cur)
                            frontZ[key] = p.z;
                    }
                }

                var tris = new List<(Vector3 a, Vector3 b, Vector3 c, Vector3 n, Vector3 cent)>(4096);
                for (int s = 0; s < bodyMesh.subMeshCount; s++)
                {
                    int[] idx = bodyMesh.GetTriangles(s);
                    for (int t = 0; t < idx.Length; t += 3)
                    {
                        Vector3 a = bv[idx[t]], b = bv[idx[t + 1]], c = bv[idx[t + 2]];
                        Vector3 cent = (a + b + c) * (1f / 3f);
                        if (Mathf.Abs(cent.x) > 0.17f || cent.y < 0.68f || cent.y > 0.99f || cent.z < 0.02f)
                            continue;
                        if (cent.y >= 0.75f && cent.y <= 0.93f && Mathf.Abs(cent.x) >= 0.02f && Mathf.Abs(cent.x) <= 0.13f && cent.z < 0.095f)
                        {
                            long key = ((long)(Mathf.RoundToInt(cent.x / 0.015f) + 1000) << 20) | (long)(Mathf.RoundToInt(cent.y / 0.015f) + 1000);
                            if (frontZ.TryGetValue(key, out float fz) && cent.z < fz - 0.028f)
                                continue;
                        }
                        Vector3 n = Vector3.Cross(b - a, c - a);
                        float len = n.magnitude;
                        if (len > 1e-8f)
                            tris.Add((a, b, c, n / len, cent));
                    }
                }
                if (tris.Count == 0) return 999f;

                float maxPenMm = 0f;
                Vector3[] cv = clothMesh.vertices;
                for (int i = 0; i < cv.Length; i++)
                {
                    Vector3 cp = charRoot.InverseTransformPoint(cToW.MultiplyPoint3x4(cv[i]));
                    if (Mathf.Abs(cp.x) > 0.15f || cp.y < 0.75f || cp.y > 0.96f || cp.z < 0.03f)
                        continue;

                    float bestD2 = 0.060f * 0.060f;
                    float bestSd = 1f;
                    for (int ti = 0; ti < tris.Count; ti++)
                    {
                        var tr = tris[ti];
                        if ((cp - tr.cent).sqrMagnitude > 0.070f * 0.070f) continue;
                        Vector3 q = ClosestPointOnTriangle(cp, tr.a, tr.b, tr.c);
                        float d2 = (cp - q).sqrMagnitude;
                        if (d2 < bestD2)
                        {
                            bestD2 = d2;
                            bestSd = Vector3.Dot(cp - q, tr.n);
                        }
                    }
                    if (bestD2 < 0.059f * 0.059f && bestSd < 0f)
                    {
                        float penMm = -bestSd * 1000f;
                        if (penMm > maxPenMm) maxPenMm = penMm;
                    }
                }
                return maxPenMm;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bodyMesh);
                UnityEngine.Object.DestroyImmediate(clothMesh);
            }
        }

        public static void CaptureMhWitchThreeVariantsPreviewBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            string outSheet1 = GetArg("-outputSheet1", "../work_unity/previews/mh_witch_3variants_front_v01.png");
            string outSheet2 = GetArg("-outputSheet2", "../work_unity/previews/mh_witch_bust_sag_macro_v01.png");
            string outSheet3 = GetArg("-outputSheet3", "../work_unity/previews/mh_witch_back_and_details_v01.png");

            int exitCode = 1;
            GameObject[] sceneRoots = null;
            bool[] sceneRootOrigActive = null;
            GameObject charGo = null;
            GameObject keyLightGo = null;
            GameObject fillLightGo = null;
            GameObject camGo = null;
            Texture2D sheet1 = null;
            Texture2D sheet2 = null;
            Texture2D sheet3 = null;
            try
            {
                string fullOut1 = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outSheet1));
                string fullOut2 = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outSheet2));
                string fullOut3 = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outSheet3));
                Directory.CreateDirectory(Path.GetDirectoryName(fullOut1) ?? ".");
                Directory.CreateDirectory(Path.GetDirectoryName(fullOut2) ?? ".");
                Directory.CreateDirectory(Path.GetDirectoryName(fullOut3) ?? ".");

                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                if (menuCtrl == null)
                    throw new InvalidOperationException("SettingsMenuController missing.");

                var app = menuCtrl.CharacterAppearance ?? menuCtrl.GetComponent<CharacterAppearanceController>();
                menuCtrl.InitializeState();

                sceneRoots = menuCtrl.gameObject.scene.GetRootGameObjects();
                sceneRootOrigActive = new bool[sceneRoots.Length];
                for (int ri = 0; ri < sceneRoots.Length; ri++)
                {
                    if (sceneRoots[ri] != null)
                    {
                        sceneRootOrigActive[ri] = sceneRoots[ri].activeSelf;
                        sceneRoots[ri].SetActive(false);
                    }
                }

                GameObject basePrefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/Milltina/Milltina_Base.prefab");
                if (basePrefabAsset == null)
                    throw new FileNotFoundException("Missing Assets/GameCharacters/Milltina/Milltina_Base.prefab");

                charGo = UnityEngine.Object.Instantiate(basePrefabAsset);
                charGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                charGo.transform.localScale = Vector3.one;

                Animator anim = charGo.GetComponentInChildren<Animator>(true);
                if (anim != null) anim.enabled = false;
                var neckLen = charGo.GetComponent<NeckLengthController>();

                app.BindCharacter(charGo);

                Transform uArmL = anim != null ? anim.GetBoneTransform(HumanBodyBones.LeftUpperArm) : null;
                Transform uArmR = anim != null ? anim.GetBoneTransform(HumanBodyBones.RightUpperArm) : null;
                Transform lArmL = anim != null ? anim.GetBoneTransform(HumanBodyBones.LeftLowerArm) : null;
                Transform lArmR = anim != null ? anim.GetBoneTransform(HumanBodyBones.RightLowerArm) : null;
                Quaternion restArmL = uArmL != null ? uArmL.localRotation : Quaternion.identity;
                Quaternion restArmR = uArmR != null ? uArmR.localRotation : Quaternion.identity;

                foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (c != null) c.enabled = false;
                foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (l != null) l.enabled = false;

                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = new Color(0.62f, 0.60f, 0.58f, 1f);
                RenderSettings.ambientEquatorColor = new Color(0.46f, 0.44f, 0.44f, 1f);
                RenderSettings.ambientGroundColor = new Color(0.28f, 0.26f, 0.28f, 1f);

                keyLightGo = new GameObject("MhWitchPreviewKeyLight");
                var keyL = keyLightGo.AddComponent<Light>();
                keyL.type = LightType.Directional;
                keyL.intensity = 1.18f;
                keyL.color = new Color(1.00f, 0.97f, 0.94f, 1f);
                keyL.shadows = LightShadows.None;
                keyLightGo.transform.rotation = Quaternion.Euler(26f, 162f, 0f);

                fillLightGo = new GameObject("MhWitchPreviewFillLight");
                var fillL = fillLightGo.AddComponent<Light>();
                fillL.type = LightType.Directional;
                fillL.intensity = 0.54f;
                fillL.color = new Color(0.88f, 0.92f, 1.00f, 1f);
                fillL.shadows = LightShadows.None;
                fillLightGo.transform.rotation = Quaternion.Euler(18f, -35f, 0f);

                camGo = new GameObject("MhWitchPreviewCamera");
                Camera cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.16f, 0.19f, 1f);
                cam.fieldOfView = 30f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 20f;
                cam.allowHDR = false;
                cam.allowMSAA = true;

                var allSmrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int i = 0; i < allSmrs.Length; i++)
                {
                    if (allSmrs[i] == null) continue;
                    allSmrs[i].forceMatrixRecalculationPerRender = true;
                    allSmrs[i].updateWhenOffscreen = true;
                }

                void PoseStandingAPose(int variantIndex)
                {
                    if (uArmL != null) uArmL.localRotation = restArmL;
                    if (uArmR != null) uArmR.localRotation = restArmR;

                    app.SelectBodyVariant(variantIndex, allowBlackout: false);
                    if (neckLen != null && neckLen.isActiveAndEnabled)
                        neckLen.ApplyNeckLength();

                    if (uArmL != null && lArmL != null)
                    {
                        Vector3 dL = (lArmL.position - uArmL.position).normalized;
                        Vector3 tL = (dL * Mathf.Cos(56f * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(56f * Mathf.Deg2Rad)).normalized;
                        uArmL.rotation = Quaternion.FromToRotation(dL, tL) * uArmL.rotation;
                    }
                    if (uArmR != null && lArmR != null)
                    {
                        Vector3 dR = (lArmR.position - uArmR.position).normalized;
                        Vector3 tR = (dR * Mathf.Cos(56f * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(56f * Mathf.Deg2Rad)).normalized;
                        uArmR.rotation = Quaternion.FromToRotation(dR, tR) * uArmR.rotation;
                    }

                    app.SyncFitAndCoupledBlendShapes();
                }

                void WarmupRender(int w, int h)
                {
                    RenderTexture rt = null;
                    Texture2D tmp = null;
                    try
                    {
                        rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
                        rt.antiAliasing = 4;
                        rt.Create();
                        cam.targetTexture = rt;
                        cam.Render();
                        RenderTexture.active = rt;
                        tmp = new Texture2D(16, 16, TextureFormat.RGB24, false);
                        tmp.ReadPixels(new Rect(0, 0, 16, 16), 0, 0);
                        tmp.Apply();
                        GL.Flush();
                    }
                    finally
                    {
                        if (tmp != null) UnityEngine.Object.DestroyImmediate(tmp);
                        if (cam != null && cam.targetTexture == rt) cam.targetTexture = null;
                        if (RenderTexture.active == rt) RenderTexture.active = null;
                        if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                    }
                }

                Color32[] RenderTile(int w, int h, Vector3 camPos, Vector3 lookAt, out float meanLuma)
                {
                    cam.transform.position = camPos;
                    cam.transform.LookAt(lookAt, Vector3.up);
                    RenderTexture rt = null;
                    Texture2D tex = null;
                    try
                    {
                        rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
                        rt.antiAliasing = 4;
                        rt.Create();
                        cam.targetTexture = rt;
                        cam.Render();
                        RenderTexture.active = rt;
                        tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                        tex.Apply();
                        GL.Flush();
                        Color32[] pixels = tex.GetPixels32();
                        double sumL = 0;
                        for (int i = 0; i < pixels.Length; i += 4)
                            sumL += (0.299 * pixels[i].r + 0.587 * pixels[i].g + 0.114 * pixels[i].b);
                        meanLuma = (float)(sumL / Math.Max(1, pixels.Length / 4));
                        return pixels;
                    }
                    finally
                    {
                        if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
                        if (cam != null && cam.targetTexture == rt) cam.targetTexture = null;
                        if (RenderTexture.active == rt) RenderTexture.active = null;
                        if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                    }
                }

                // Select Preset 3 (ウィッチ)
                app.SelectOutfitPreset(3);
                PoseStandingAPose(0);
                WarmupRender(256, 256);

                // SHEET 1 (3x2): Full Body + Upper Bust/Hat/Cloak Closeup across Cow0 / Cow100 / PlusXL
                int tileW = 600, tileH = 740;
                sheet1 = new Texture2D(tileW * 3, tileH * 2, TextureFormat.RGB24, false);
                var lumas = new List<float>(12);

                for (int vi = 0; vi < 3; vi++)
                {
                    PoseStandingAPose(vi);
                    Color32[] fullPx = RenderTile(
                        tileW, tileH,
                        camPos: new Vector3(0.46f, 0.72f, 3.25f),
                        lookAt: new Vector3(0.00f, 0.64f, 0.02f),
                        out float lumaFull);
                    lumas.Add(lumaFull);
                    BlitTile(sheet1, fullPx, tileW, tileH, vi * tileW, tileH);

                    Color32[] closePx = RenderTile(
                        tileW, tileH,
                        camPos: new Vector3(0.44f, 0.96f, 1.24f),
                        lookAt: new Vector3(0.00f, 0.93f, 0.05f),
                        out float lumaClose);
                    lumas.Add(lumaClose);
                    BlitTile(sheet1, closePx, tileW, tileH, vi * tileW, 0);
                }

                DrawGridDividers(sheet1, 3, 2, tileW, tileH);
                DrawHeaderBanner(sheet1, 0, tileH, tileW, tileH, "1: COW0 (MH WITCH)");
                DrawHeaderBanner(sheet1, tileW, tileH, tileW, tileH, "2: COW100 (MH WITCH)");
                DrawHeaderBanner(sheet1, tileW * 2, tileH, tileW, tileH, "3: PLUSXL (MH WITCH)");
                DrawHeaderBanner(sheet1, 0, 0, tileW, tileH, "1: COW0 BUST CLOSEUP");
                DrawHeaderBanner(sheet1, tileW, 0, tileW, tileH, "2: COW100 BUST CLOSEUP");
                DrawHeaderBanner(sheet1, tileW * 2, 0, tileW, tileH, "3: PLUSXL BUST CLOSEUP");
                sheet1.Apply();
                File.WriteAllBytes(fullOut1, sheet1.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(sheet1);
                sheet1 = null;

                // SHEET 2 (3x2): Top=Static Rest Macro | Bottom=Live SoftBody Gravity-Sag + Downward Bounce Macro
                sheet2 = new Texture2D(tileW * 3, tileH * 2, TextureFormat.RGB24, false);
                var prevSoftBody = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                Vector3[] macroCamPos =
                {
                    new Vector3(0.18f, 0.86f, 0.78f),
                    new Vector3(0.18f, 0.85f, 0.80f),
                    new Vector3(0.18f, 0.82f, 0.84f)
                };
                Vector3[] macroLookAt =
                {
                    new Vector3(0.00f, 0.82f, 0.12f),
                    new Vector3(0.00f, 0.81f, 0.13f),
                    new Vector3(0.00f, 0.77f, 0.15f)
                };
                for (int vi = 0; vi < 3; vi++)
                {
                    PoseStandingAPose(vi);
                    Color32[] macroPx = RenderTile(tileW, tileH, macroCamPos[vi], macroLookAt[vi], out float lumaM);
                    lumas.Add(lumaM);
                    BlitTile(sheet2, macroPx, tileW, tileH, vi * tileW, tileH);

                    if (prevSoftBody != null)
                    {
                        for (int step = 0; step < 90; step++)
                            prevSoftBody.StepSoftBody(1f / 60f);
                        if (prevSoftBody.breastLeft != null && prevSoftBody.breastRight != null)
                        {
                            prevSoftBody.breastLeft.localPosition += new Vector3(0f, -0.012f, 0f);
                            prevSoftBody.breastRight.localPosition += new Vector3(0f, -0.012f, 0f);
                            prevSoftBody.breastLeft.localRotation = Quaternion.Euler(10f, 0f, 0f) * prevSoftBody.breastLeft.localRotation;
                            prevSoftBody.breastRight.localRotation = Quaternion.Euler(10f, 0f, 0f) * prevSoftBody.breastRight.localRotation;
                        }
                    }
                    Color32[] sagPx = RenderTile(tileW, tileH, macroCamPos[vi], macroLookAt[vi] + new Vector3(0f, -0.012f, 0f), out float lumaSag);
                    lumas.Add(lumaSag);
                    BlitTile(sheet2, sagPx, tileW, tileH, vi * tileW, 0);
                }
                DrawGridDividers(sheet2, 3, 2, tileW, tileH);
                DrawHeaderBanner(sheet2, 0, tileH, tileW, tileH, "1: COW0 BIKINI MACRO");
                DrawHeaderBanner(sheet2, tileW, tileH, tileW, tileH, "2: COW100 BIKINI MACRO");
                DrawHeaderBanner(sheet2, tileW * 2, tileH, tileW, tileH, "3: PLUSXL BIKINI MACRO");
                DrawHeaderBanner(sheet2, 0, 0, tileW, tileH, "1: COW0 RUNTIME SAG+BOUNCE");
                DrawHeaderBanner(sheet2, tileW, 0, tileW, tileH, "2: COW100 RUNTIME SAG+BOUNCE");
                DrawHeaderBanner(sheet2, tileW * 2, 0, tileW, tileH, "3: PLUSXL RUNTIME SAG+BOUNCE");
                sheet2.Apply();
                File.WriteAllBytes(fullOut2, sheet2.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(sheet2);
                sheet2 = null;

                // SHEET 3 (3x1): Back View (Sheer Cape + Hip Chains) | Hat & Cape Closeup | Flat Witch Shoes Closeup
                sheet3 = new Texture2D(tileW * 3, tileH, TextureFormat.RGB24, false);

                PoseStandingAPose(2); // PlusXL Back 3/4 view
                Color32[] backPx = RenderTile(
                    tileW, tileH,
                    camPos: new Vector3(0.80f, 0.72f, -3.15f),
                    lookAt: new Vector3(0.00f, 0.65f, 0.00f),
                    out float lumaBack);
                lumas.Add(lumaBack);
                BlitTile(sheet3, backPx, tileW, tileH, 0, 0);

                // Hat & Sheer Cape closeup on Cow100
                PoseStandingAPose(1);
                Color32[] hatPx = RenderTile(
                    tileW, tileH,
                    camPos: new Vector3(-0.46f, 1.15f, 1.00f),
                    lookAt: new Vector3(0.02f, 1.06f, 0.02f),
                    out float lumaHat);
                lumas.Add(lumaHat);
                BlitTile(sheet3, hatPx, tileW, tileH, tileW, 0);

                // Flat Witch Shoes & Right Thigh Garter Band closeup
                PoseStandingAPose(1);
                Color32[] shoesPx = RenderTile(
                    tileW, tileH,
                    camPos: new Vector3(0.45f, 0.24f, 0.92f),
                    lookAt: new Vector3(0.00f, 0.16f, 0.00f),
                    out float lumaShoes);
                lumas.Add(lumaShoes);
                BlitTile(sheet3, shoesPx, tileW, tileH, tileW * 2, 0);

                DrawGridDividers(sheet3, 3, 1, tileW, tileH);
                DrawHeaderBanner(sheet3, 0, 0, tileW, tileH, "PLUSXL BACK (SHEER CAPE)");
                DrawHeaderBanner(sheet3, tileW, 0, tileW, tileH, "HAT AND CAPE DETAIL");
                DrawHeaderBanner(sheet3, tileW * 2, 0, tileW, tileH, "FLAT SHOES AND GARTER");
                sheet3.Apply();
                File.WriteAllBytes(fullOut3, sheet3.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(sheet3);
                sheet3 = null;

                long bytes1 = new FileInfo(fullOut1).Length;
                long bytes2 = new FileInfo(fullOut2).Length;
                long bytes3 = new FileInfo(fullOut3).Length;
                float minLuma = 999f;
                foreach (float l in lumas) if (l < minLuma) minLuma = l;
                bool ok = bytes1 > 50000 && bytes2 > 50000 && bytes3 > 50000 && minLuma > 25f;

                Debug.Log($"MHWITCH_PREVIEW_DIAG: sheet1={bytes1}B sheet2={bytes2}B sheet3={bytes3}B minTileLuma={minLuma:F1} ok={ok}");
                Debug.Log(
                    "RESULT_JSON:{" +
                    $"\"ok\":{(ok ? "true" : "false")}," +
                    $"\"sheet1\":\"{EscapeJson(fullOut1)}\",\"sheet1Bytes\":{bytes1}," +
                    $"\"sheet2\":\"{EscapeJson(fullOut2)}\",\"sheet2Bytes\":{bytes2}," +
                    $"\"sheet3\":\"{EscapeJson(fullOut3)}\",\"sheet3Bytes\":{bytes3}," +
                    $"\"minTileLuma\":{minLuma.ToString("F1", CultureInfo.InvariantCulture)}" +
                    "}");

                exitCode = ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                Debug.LogError($"MHWITCH_PREVIEW_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                exitCode = 1;
            }
            finally
            {
                RenderTexture.active = null;
                if (camGo != null)
                {
                    var previewCam = camGo.GetComponent<Camera>();
                    if (previewCam != null) previewCam.targetTexture = null;
                    UnityEngine.Object.DestroyImmediate(camGo);
                }
                if (keyLightGo != null) UnityEngine.Object.DestroyImmediate(keyLightGo);
                if (fillLightGo != null) UnityEngine.Object.DestroyImmediate(fillLightGo);
                if (charGo != null) UnityEngine.Object.DestroyImmediate(charGo);
                if (sheet1 != null) UnityEngine.Object.DestroyImmediate(sheet1);
                if (sheet2 != null) UnityEngine.Object.DestroyImmediate(sheet2);
                if (sheet3 != null) UnityEngine.Object.DestroyImmediate(sheet3);
                if (sceneRoots != null && sceneRootOrigActive != null)
                {
                    for (int ri = 0; ri < sceneRoots.Length && ri < sceneRootOrigActive.Length; ri++)
                        if (sceneRoots[ri] != null) sceneRoots[ri].SetActive(sceneRootOrigActive[ri]);
                }
            }
            EditorApplication.Exit(exitCode);
        }

        #endregion
    }
}
