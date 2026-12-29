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
        public const string NutsBunnyRootDir = "Assets/GameCharacters/Milltina/Outfits/NutsBunny";
        public const string NutsBunnyMatDir = NutsBunnyRootDir + "/Materials";
        public const string NutsBunnyMatSpecPath = NutsBunnyMatDir + "/nutsbunny_mat_specs.json";
        public const string NutsBunnyFittedFbxPath = NutsBunnyRootDir + "/NutsBunny_Milltina_Fitted_v01.fbx";
        public const string NutsBunnySpringContainerName = "SpringBones_NutsBunny";

        private struct NutsBunnyMeshSpec
        {
            public string srcMeshName;
            public string dstObjectName;
            public bool isFurTail;
        }

        private static readonly NutsBunnyMeshSpec[] NutsBunnyMeshes =
        {
            new NutsBunnyMeshSpec { srcMeshName = "Nuts_Bunny_Body",  dstObjectName = "NutsBunny_Body"   },
            new NutsBunnyMeshSpec { srcMeshName = "Nuts_Collar",      dstObjectName = "NutsBunny_Collar" },
            new NutsBunnyMeshSpec { srcMeshName = "Nuts_Tie_2",       dstObjectName = "NutsBunny_Tie_2"  },
            new NutsBunnyMeshSpec { srcMeshName = "Nuts_Tie",         dstObjectName = "NutsBunny_Tie"    },
            new NutsBunnyMeshSpec { srcMeshName = "Nuts_Bunny_Cuffs", dstObjectName = "NutsBunny_Cuffs"  },
            new NutsBunnyMeshSpec { srcMeshName = "Nuts_Bunny_Heel",  dstObjectName = "NutsBunny_Heel"   },
            new NutsBunnyMeshSpec { srcMeshName = "Nuts_Bunny_Ear",   dstObjectName = "NutsBunny_Ear"    },
            new NutsBunnyMeshSpec { srcMeshName = "Nuts_Bunny_Tail",  dstObjectName = "NutsBunny_Tail", isFurTail = true }
        };

        private static readonly (string srcRootName, string milltinaParentBoneName)[] NutsBunnyBoneAttachments =
        {
            ("Nuts_Bunny_Ear_Root",  "Head"),
            ("Nuts_Bunny_Tail_Root", "Hips")
        };

        #region Graft Nuts Bunny Outfit to Milltina_Base.prefab

        public static void GraftNutsBunnyOutfitToMilltinaBaseBatch()
        {
            string basePrefabPath = GetArg("-basePrefab", "Assets/GameCharacters/Milltina/Milltina_Base.prefab");
            string fbxPath = GetArg("-fbxPath", NutsBunnyFittedFbxPath);
            try
            {
                string summary = GraftNutsBunnyOutfitToMilltinaBase(basePrefabPath, fbxPath);
                Debug.Log("RESULT_JSON:" + summary);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"NUTSBUNNY_GRAFT_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        public static string GraftNutsBunnyOutfitToMilltinaBase(
            string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab",
            string fbxPath = NutsBunnyFittedFbxPath)
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var modelImp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (modelImp == null)
                throw new FileNotFoundException($"Nuts Bunny FBX not found at '{fbxPath}'.");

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

            var matsByName = BuildNutsBunnyMaterials(out int matsTotal, out int matsWithTex, out int errShaders, out string furShaderUsed);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbxAsset == null)
                throw new InvalidOperationException($"Failed to load Nuts Bunny FBX '{fbxPath}'.");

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

                // Clean previous Nuts Bunny grafts for idempotency
                for (int i = 0; i < NutsBunnyBoneAttachments.Length; i++)
                {
                    if (millBoneMapCI.TryGetValue(NutsBunnyBoneAttachments[i].milltinaParentBoneName, out Transform parentBone) && parentBone != null)
                    {
                        Transform oldSub = parentBone.Find(NutsBunnyBoneAttachments[i].srcRootName);
                        if (oldSub != null) UnityEngine.Object.DestroyImmediate(oldSub.gameObject);
                    }
                }
                for (int i = 0; i < NutsBunnyMeshes.Length; i++)
                {
                    Transform oldMeshT = prefabRoot.transform.Find(NutsBunnyMeshes[i].dstObjectName);
                    if (oldMeshT != null) UnityEngine.Object.DestroyImmediate(oldMeshT.gameObject);
                }
                Transform oldSp = secondaryRoot.Find(NutsBunnySpringContainerName);
                if (oldSp != null) UnityEngine.Object.DestroyImmediate(oldSp.gameObject);

                var outfitColliders = EnsureLunabelleBodyColliders(millBoneMapCI);

                GameObject srcInst = UnityEngine.Object.Instantiate(fbxAsset);
                srcInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                srcInst.transform.localScale = Vector3.one;
                try
                {
                    var srcToDstBones = new Dictionary<Transform, Transform>(64);
                    var dstNbByName = new Dictionary<string, Transform>(StringComparer.Ordinal);

                    for (int i = 0; i < NutsBunnyBoneAttachments.Length; i++)
                    {
                        string srcRootName = NutsBunnyBoneAttachments[i].srcRootName;
                        string parentBoneName = NutsBunnyBoneAttachments[i].milltinaParentBoneName;
                        Transform srcRoot = FindDescendantByName(srcInst.transform, srcRootName);
                        if (srcRoot == null)
                        {
                            Debug.LogWarning($"NUTSBUNNY_GRAFT_WARN: Bone root '{srcRootName}' not found in FBX.");
                            continue;
                        }
                        if (!millBoneMapCI.TryGetValue(parentBoneName, out Transform dstParent) || dstParent == null)
                        {
                            Debug.LogWarning($"NUTSBUNNY_GRAFT_WARN: Milltina parent bone '{parentBoneName}' not found.");
                            continue;
                        }
                        Transform cloned = CloneBoneHierarchyPreservingWorldTransform(srcRoot, dstParent, srcToDstBones);
                        foreach (var ct in cloned.GetComponentsInChildren<Transform>(true))
                            if (ct != null && !dstNbByName.ContainsKey(ct.name))
                                dstNbByName[ct.name] = ct;
                        graftedBoneTrees++;
                    }

                    SkinnedMeshRenderer[] instSmrs = srcInst.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    var smrByName = new Dictionary<string, SkinnedMeshRenderer>(StringComparer.OrdinalIgnoreCase);
                    foreach (var s in instSmrs)
                        if (s != null && !smrByName.ContainsKey(s.gameObject.name))
                            smrByName[s.gameObject.name] = s;

                    if (!matsByName.TryGetValue("NutsBunny_Black", out Material blackMat) || blackMat == null)
                        throw new InvalidOperationException("Missing built material NutsBunny_Black.");
                    if (!matsByName.TryGetValue("NutsBunny_Fur", out Material furMat) || furMat == null)
                        throw new InvalidOperationException("Missing built material NutsBunny_Fur.");

                    for (int mi = 0; mi < NutsBunnyMeshes.Length; mi++)
                    {
                        NutsBunnyMeshSpec ms = NutsBunnyMeshes[mi];
                        if (!smrByName.TryGetValue(ms.srcMeshName, out SkinnedMeshRenderer srcSmr) || srcSmr.sharedMesh == null)
                            throw new InvalidOperationException($"Expected Nuts Bunny mesh '{ms.srcMeshName}' missing in '{fbxPath}'.");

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
                                dstBones[bi] = dstSmr.rootBone;
                            }
                        }
                        if (missingBones > 0)
                            Debug.LogWarning($"NUTSBUNNY_GRAFT_WARN: mesh={ms.dstObjectName} missingBones={missingBones}");
                        dstSmr.bones = dstBones;

                        int subCount = srcSmr.sharedMesh.subMeshCount;
                        var dstMats = new Material[subCount];
                        for (int si = 0; si < subCount; si++)
                            dstMats[si] = ms.isFurTail ? furMat : blackMat;
                        dstSmr.sharedMaterials = dstMats;

                        dstGo.SetActive(false);
                        graftedMeshes++;
                    }

                    // Build calibrated VRMSpringBones for Nuts Bunny ears & fluffy tail (inactive until Preset 2)
                    var spGo = new GameObject(NutsBunnySpringContainerName);
                    spGo.transform.SetParent(secondaryRoot, worldPositionStays: false);

                    createdSprings += AddOutfitSpringBone(spGo, "NutsBunny_Ear", dstNbByName,
                        new[] { "Nuts_Bunny_Ear.001.L", "Nuts_Bunny_Ear.001.R" },
                        stiffness: 1.35f, drag: 0.48f, gravity: 0.04f, hitRadius: 0.012f,
                        outfitColliders.headOnly, startEnabled: true);

                    createdSprings += AddOutfitSpringBone(spGo, "NutsBunny_Tail", dstNbByName,
                        new[] { "Nuts_Bunny_Tail.000" },
                        stiffness: 1.50f, drag: 0.52f, gravity: 0.03f, hitRadius: 0.015f,
                        outfitColliders.torsoAndHips, startEnabled: true);

                    spGo.SetActive(false);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(srcInst);
                }

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                Debug.Log($"NUTSBUNNY_GRAFT_DIAG: meshes={graftedMeshes}/{NutsBunnyMeshes.Length} boneTrees={graftedBoneTrees}/{NutsBunnyBoneAttachments.Length} springs={createdSprings} matsWithTex={matsWithTex}/{matsTotal} errShaders={errShaders} furShader={furShaderUsed}");

                return "{" +
                    "\"ok\":true," +
                    $"\"meshes\":{graftedMeshes}," +
                    $"\"boneTrees\":{graftedBoneTrees}," +
                    $"\"springs\":{createdSprings}," +
                    $"\"matsTotal\":{matsTotal}," +
                    $"\"matsWithTex\":{matsWithTex}," +
                    $"\"errShaders\":{errShaders}," +
                    $"\"furShader\":\"{EscapeJson(furShaderUsed)}\"" +
                    "}";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        private static Dictionary<string, Material> BuildNutsBunnyMaterials(
            out int matsTotal, out int matsWithTex, out int errShaders, out string furShaderUsed)
        {
            matsTotal = 0;
            matsWithTex = 0;
            errShaders = 0;
            furShaderUsed = string.Empty;

            string specFullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", NutsBunnyMatSpecPath));
            if (!File.Exists(specFullPath))
                throw new FileNotFoundException($"Nuts Bunny material spec JSON not found: '{specFullPath}'.");

            string jsonText = File.ReadAllText(specFullPath, Encoding.UTF8);
            var specFile = JsonUtility.FromJson<LunabelleMatSpecsFile>(jsonText);
            if (specFile == null || specFile.materials == null || specFile.materials.Length == 0)
                throw new InvalidOperationException("Failed to parse nutsbunny_mat_specs.json.");

            EnsureAssetFolder(NutsBunnyMatDir);

            Material templateOpaque = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameCharacters/Milltina/Materials/Milltina_Costume_Black.mat");
            Material templateTrans = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameCharacters/Milltina/Materials/Milltina_Hair_Alpha.mat");
            Shader shOpaque = Shader.Find("Hidden/lilSSRT/RTAO/OpaqueOutline") ?? (templateOpaque != null ? templateOpaque.shader : Shader.Find("lilToon"));
            Shader shGpzOpaque = Shader.Find("Hidden/GPZ_lilSSRT/OpaqueOutline") ?? shOpaque;
            Shader shTrans = Shader.Find("Hidden/lilSSRT/TransparentOutline") ?? (templateTrans != null ? templateTrans.shader : Shader.Find("Hidden/lilToonTransparent"));
            Shader shFur = Shader.Find("Hidden/lilSSRT/FurTwoPass")
                        ?? Shader.Find("Hidden/lilSSRT/RTAO/FurTwoPass")
                        ?? Shader.Find("Hidden/lilToonFurTwoPass")
                        ?? shOpaque;
            furShaderUsed = shFur != null ? shFur.name : "null";

            var rtPosX = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/+X.renderTexture");
            var rtNegX = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-X.renderTexture");
            var rtPosZ = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/+Z.renderTexture");
            var rtNegZ = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-Z.renderTexture");
            var rtNegY = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-Y.renderTexture");
            var defaultFurNoise = AssetDatabase.LoadAssetAtPath<Texture2D>("Packages/jp.lilxyzw.liltoon/Texture/lil_noise_fur.png");

            // Configure importers for project-local textures under Assets/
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
                "_MetallicGlossMap", "_OutlineTex", "_OutlineWidthMask", "_FurNoiseMask"
            };

            for (int i = 0; i < specFile.materials.Length; i++)
            {
                var entry = specFile.materials[i];
                bool isFur = string.Equals(entry.shaderKind, "fur", StringComparison.OrdinalIgnoreCase);
                bool isTrans = string.Equals(entry.shaderKind, "transparent", StringComparison.OrdinalIgnoreCase);
                // Only build NutsBunny_Black and NutsBunny_Fur (NutsBunny_Suke is unused optional)
                if (isTrans) continue;

                string matPath = $"{NutsBunnyMatDir}/{entry.name}.mat";
                bool useGpzCloth = !isFur && string.Equals(entry.name, "NutsBunny_Black", StringComparison.OrdinalIgnoreCase);
                Shader targetShader = isFur ? shFur : (useGpzCloth ? shGpzOpaque : shOpaque);

                Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null)
                {
                    mat = templateOpaque != null ? new Material(templateOpaque) : new Material(targetShader);
                    mat.name = entry.name;
                    AssetDatabase.CreateAsset(mat, matPath);
                }

                if (templateOpaque != null)
                    mat.CopyPropertiesFromMaterial(templateOpaque);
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
                            (!isFur && (string.Equals(fp.key, "_SrcBlend", StringComparison.Ordinal) ||
                                        string.Equals(fp.key, "_DstBlend", StringComparison.Ordinal) ||
                                        string.Equals(fp.key, "_ZWrite", StringComparison.Ordinal))))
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
                        if (tex == null && string.Equals(ts.prop, "_FurNoiseMask", StringComparison.Ordinal))
                            tex = defaultFurNoise;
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
                if (isFur && defaultFurNoise != null && mat.HasProperty("_FurNoiseMask") && mat.GetTexture("_FurNoiseMask") == null)
                    mat.SetTexture("_FurNoiseMask", defaultFurNoise);

                if (!isFur && mat.HasProperty("_OutlineWidth"))
                    mat.SetFloat("_OutlineWidth", Mathf.Min(mat.GetFloat("_OutlineWidth"), 0.045f));

                // Unified Milltina lilSSRT lighting spec (RTAO ON for opaque, OFF for fur/transparent for RTX 50 safety)
                bool enableRtao = !isFur && !isTrans;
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
                                 (mat.HasProperty("_FurNoiseMask") && mat.GetTexture("_FurNoiseMask") != null) ||
                                 (mat.HasProperty("_MatCapTex") && mat.GetTexture("_MatCapTex") != null);
                if (hasAnyTex) matsWithTex++;
                if (mat.shader == null || mat.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
                    errShaders++;
            }

            return result;
        }

        #endregion

        #region Runtime 3-Variant Nuts Bunny Diagnosis & Preview Capture

        public static void DiagnoseNutsBunnyThreeVariantsBatch()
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

                // 1) Boot Default integrity (Preset 0 active, >=3 outfit presets populated, all NutsBunny_* OFF)
                bool bootDefaultOk = app.ActiveOutfitPresetIndex == 0 && app.PopulatedOutfitPresetCount >= 3;
                var nutsSmrs = new List<SkinnedMeshRenderer>(10);
                SkinnedMeshRenderer bodySmr = null;
                foreach (var smr in charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == null) continue;
                    if (string.Equals(smr.gameObject.name, "Milltina_body", StringComparison.OrdinalIgnoreCase))
                        bodySmr = smr;
                    if (smr.gameObject.name.StartsWith("NutsBunny_", StringComparison.OrdinalIgnoreCase))
                    {
                        nutsSmrs.Add(smr);
                        if (smr.gameObject.activeSelf) bootDefaultOk = false;
                    }
                }

                // 2) Switch to Preset 2 (ナッツバニー)
                app.SelectOutfitPreset(2);
                var cowTailGo = charGo.transform.Find("Milltina_cow_tail")?.gameObject;
                var bunnyTailGo = charGo.transform.Find("NutsBunny_Tail")?.gameObject;
                var tie2Go = charGo.transform.Find("NutsBunny_Tie_2")?.gameObject;
                var tieGo = charGo.transform.Find("NutsBunny_Tie")?.gameObject;

                int heel1Idx = bodySmr != null && bodySmr.sharedMesh != null ? bodySmr.sharedMesh.GetBlendShapeIndex("Foot_heel") : -1;
                int heel2Idx = bodySmr != null && bodySmr.sharedMesh != null ? bodySmr.sharedMesh.GetBlendShapeIndex("Foot_heel2") : -1;
                int pantyIdx = bodySmr != null && bodySmr.sharedMesh != null ? bodySmr.sharedMesh.GetBlendShapeIndex("Panty_squeeze") : -1;

                bool nutsSwitchOk =
                    app.ActiveOutfitPresetIndex == 2 &&
                    app.IsOutfitPartEnabledById("tops") &&
                    app.IsOutfitPartEnabledById("choker") &&
                    app.IsOutfitPartEnabledById("ribbon") &&
                    !app.IsOutfitPartEnabledById("necktie") &&
                    app.IsOutfitPartEnabledById("cuffs") &&
                    app.IsOutfitPartEnabledById("shoes") &&
                    app.IsOutfitPartEnabledById("bunny_ear") &&
                    app.IsOutfitPartEnabledById("bunny_tail") &&
                    bunnyTailGo != null && bunnyTailGo.activeSelf &&
                    (cowTailGo == null || !cowTailGo.activeSelf) &&
                    tie2Go != null && tie2Go.activeSelf &&
                    tieGo != null && !tieGo.activeSelf &&
                    heel1Idx >= 0 && bodySmr.GetBlendShapeWeight(heel1Idx) > 99f &&
                    heel2Idx >= 0 && bodySmr.GetBlendShapeWeight(heel2Idx) > 99f &&
                    pantyIdx >= 0 && bodySmr.GetBlendShapeWeight(pantyIdx) > 99f;

                // Test Necktie <-> Bow Tie exclusive toggle
                app.ToggleOutfitPartById("necktie");
                bool necktieSwitchOk =
                    app.IsOutfitPartEnabledById("necktie") &&
                    !app.IsOutfitPartEnabledById("ribbon") &&
                    tieGo != null && tieGo.activeSelf &&
                    tie2Go != null && !tie2Go.activeSelf;
                app.ToggleOutfitPartById("ribbon"); // restore Bow Tie
                bool bowtieRestoreOk =
                    app.IsOutfitPartEnabledById("ribbon") &&
                    !app.IsOutfitPartEnabledById("necktie") &&
                    tie2Go != null && tie2Go.activeSelf &&
                    tieGo != null && !tieGo.activeSelf;

                // Verify Kneel B exception for Nuts Bunny: tops remains selectable, toggles cleanly, and drives 3-variant downward-mekuri BlendShapes!
                var nbBodyGo = charGo.transform.Find("NutsBunny_Body")?.gameObject;
                var nbBodySmrScene = nbBodyGo != null ? nbBodyGo.GetComponent<SkinnedMeshRenderer>() : null;
                int kbMekIdx0 = nbBodySmrScene != null && nbBodySmrScene.sharedMesh != null ? nbBodySmrScene.sharedMesh.GetBlendShapeIndex("KneelB_Mekuri_Cow0") : -1;
                int kbMekIdx1 = nbBodySmrScene != null && nbBodySmrScene.sharedMesh != null ? nbBodySmrScene.sharedMesh.GetBlendShapeIndex("KneelB_Mekuri_Cow100") : -1;
                int kbMekIdx2 = nbBodySmrScene != null && nbBodySmrScene.sharedMesh != null ? nbBodySmrScene.sharedMesh.GetBlendShapeIndex("KneelB_Mekuri_PlusXL") : -1;
                int expectedMekIdx = app.ActiveBodyVariantIndex == 0 ? kbMekIdx0 : (app.ActiveBodyVariantIndex == 1 ? kbMekIdx1 : kbMekIdx2);

                app.SetSceneTopsForcedOff(true);
                bool nbKbMekActive = expectedMekIdx >= 0 && nbBodySmrScene.GetBlendShapeWeight(expectedMekIdx) > 99f;
                bool nbKbToggleOff = !app.ToggleOutfitPartById("tops") && !app.IsOutfitPartEnabledById("tops") && nbBodyGo != null && !nbBodyGo.activeSelf;
                bool nbKbToggleOn = app.ToggleOutfitPartById("tops") && app.IsOutfitPartEnabledById("tops") && nbBodyGo != null && nbBodyGo.activeSelf &&
                                    expectedMekIdx >= 0 && nbBodySmrScene.GetBlendShapeWeight(expectedMekIdx) > 99f;
                bool nbKneelBExcOk =
                    app.IsTopsForcedOffByScene &&
                    !app.IsOutfitPartLockedDisabled("tops") &&
                    kbMekIdx0 >= 0 && kbMekIdx1 >= 0 && kbMekIdx2 >= 0 &&
                    nbKbMekActive && nbKbToggleOff && nbKbToggleOn;
                app.SetSceneTopsForcedOff(false);
                bool nbKbMekCleared = nbBodySmrScene != null &&
                                      (kbMekIdx0 < 0 || nbBodySmrScene.GetBlendShapeWeight(kbMekIdx0) < 0.5f) &&
                                      (kbMekIdx1 < 0 || nbBodySmrScene.GetBlendShapeWeight(kbMekIdx1) < 0.5f) &&
                                      (kbMekIdx2 < 0 || nbBodySmrScene.GetBlendShapeWeight(kbMekIdx2) < 0.5f);
                bool nbKneelBRestoreOk = !app.IsTopsForcedOffByScene && app.IsOutfitPartEnabledById("tops") && nbBodyGo != null && nbBodyGo.activeSelf && nbKbMekCleared;

                // Material/shader completeness across active NutsBunny renderers
                int matsChecked = 0, matsWithTex = 0, errShaders = 0;
                foreach (var smr in nutsSmrs)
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
                                 (m.HasProperty("_FurNoiseMask") && m.GetTexture("_FurNoiseMask") != null) ||
                                 (m.HasProperty("_MatCapTex") && m.GetTexture("_MatCapTex") != null))
                            matsWithTex++;
                    }
                }

                // 3) Quantitative 3-variant upright standing fit audit on clean Milltina_Base instance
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
                    app.SelectOutfitPreset(2);

                    var stNutsSmrs = new List<SkinnedMeshRenderer>(10);
                    SkinnedMeshRenderer stBodySmr = null;
                    foreach (var s in standingInst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (s == null) continue;
                        if (string.Equals(s.gameObject.name, "Milltina_body", StringComparison.OrdinalIgnoreCase)) stBodySmr = s;
                        if (s.gameObject.name.StartsWith("NutsBunny_", StringComparison.OrdinalIgnoreCase)) stNutsSmrs.Add(s);
                    }

                    var stSoftBody = standingInst.GetComponentInChildren<SoftBodyBreastController>(true);
                    for (int vi = 0; vi < 3; vi++)
                    {
                        app.SelectBodyVariant(vi, allowBlackout: false);

                        int fitActiveCount = 0;
                        foreach (var nsmr in stNutsSmrs)
                        {
                            if (nsmr.sharedMesh == null) continue;
                            int idx = nsmr.sharedMesh.GetBlendShapeIndex(fitBsNames[vi]);
                            if (idx >= 0 && nsmr.GetBlendShapeWeight(idx) > 99f)
                                fitActiveCount++;
                        }

                        var suitSmr = FindSmr(stNutsSmrs, "NutsBunny_Body");
                        float bodyChestMaxZ = MeasureSmrChestFrontMaxZ(standingInst.transform, stBodySmr, 0.72f, 0.96f);
                        float suitChestMaxZ = MeasureSmrChestFrontMaxZ(standingInst.transform, suitSmr, 0.72f, 0.96f);
                        float suitClearMm = (suitChestMaxZ - bodyChestMaxZ) * 1000f;
                        MeasureNutsBunnyExteriorPenAndUnderBustGap(
                            standingInst.transform, stBodySmr, suitSmr,
                            out float clothInsideBodyMm, out float underBustMeanGapMm, out float underBustMaxGapMm);

                        // Live in-game SoftBodyBreastController runtime sag + downward & upward bounce check!
                        float runtimeSagPenMm = 0f;
                        float runtimeBouncePenMm = 0f;
                        float runtimeBounceUpPenMm = 0f;
                        if (stSoftBody != null)
                        {
                            for (int step = 0; step < 90; step++)
                                stSoftBody.StepSoftBody(1f / 60f);
                            MeasureNutsBunnyExteriorPenAndUnderBustGap(
                                standingInst.transform, stBodySmr, suitSmr,
                                out runtimeSagPenMm, out _, out _);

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
                                MeasureNutsBunnyExteriorPenAndUnderBustGap(
                                    standingInst.transform, stBodySmr, suitSmr,
                                    out runtimeBouncePenMm, out _, out _);

                                // Strong upward bounce (-12deg lift & +10mm rise)
                                stSoftBody.breastLeft.localPosition = pL + new Vector3(0f, +0.010f, 0f);
                                stSoftBody.breastRight.localPosition = pR + new Vector3(0f, +0.010f, 0f);
                                stSoftBody.breastLeft.localRotation = Quaternion.Euler(-12f, 0f, 0f) * rL;
                                stSoftBody.breastRight.localRotation = Quaternion.Euler(-12f, 0f, 0f) * rR;
                                MeasureNutsBunnyExteriorPenAndUnderBustGap(
                                    standingInst.transform, stBodySmr, suitSmr,
                                    out runtimeBounceUpPenMm, out _, out _);

                                stSoftBody.breastLeft.localPosition = pL;
                                stSoftBody.breastRight.localPosition = pR;
                                stSoftBody.breastLeft.localRotation = rL;
                                stSoftBody.breastRight.localRotation = rR;
                            }
                        }

                        bool vOk = fitActiveCount >= 3 && bodyChestMaxZ > 0.10f &&
                                   suitClearMm >= 1.5f && suitClearMm <= 10.0f &&
                                   clothInsideBodyMm <= 2.5f &&
                                   underBustMeanGapMm <= 5.5f && underBustMaxGapMm <= 11.5f &&
                                   runtimeSagPenMm <= 2.5f && runtimeBouncePenMm <= 2.5f && runtimeBounceUpPenMm <= 2.5f;
                        if (vOk) totalFitChecksPassed++;

                        Debug.Log(
                            $"NUTSBUNNY_FIT_DIAG: variant={vNames[vi]} fitBsActive={fitActiveCount} " +
                            $"bodyMaxZ={bodyChestMaxZ:F4} suitMaxZ={suitChestMaxZ:F4} (clear={suitClearMm:+0.00;-0.00}mm, " +
                            $"extPen={clothInsideBodyMm:F2}mm, underBustGapMean={underBustMeanGapMm:F2}mm, max={underBustMaxGapMm:F2}mm, " +
                            $"runtimeSagPen={runtimeSagPenMm:F2}mm, bounceDownPen={runtimeBouncePenMm:F2}mm, bounceUpPen={runtimeBounceUpPenMm:F2}mm) ok={vOk}");

                        variantSummaries.Add(
                            $"{{\"variant\":\"{vNames[vi]}\",\"fitBsActive\":{fitActiveCount}," +
                            $"\"bodyMaxZ\":{bodyChestMaxZ.ToString("F4", CultureInfo.InvariantCulture)}," +
                            $"\"suitMaxZ\":{suitChestMaxZ.ToString("F4", CultureInfo.InvariantCulture)}," +
                            $"\"suitClearMm\":{suitClearMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"clothMaxPenMm\":{clothInsideBodyMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"underBustMeanGapMm\":{underBustMeanGapMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"underBustMaxGapMm\":{underBustMaxGapMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"runtimeSagPenMm\":{runtimeSagPenMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"runtimeBouncePenMm\":{runtimeBouncePenMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"runtimeBounceUpPenMm\":{runtimeBounceUpPenMm.ToString("F2", CultureInfo.InvariantCulture)},\"ok\":{(vOk ? "true" : "false")}}}");
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(standingInst);
                }

                // 4) Switch back to Preset 0: verify 0 leaked NutsBunny meshes AND Cow Tail cleanly restored & Foot_heel2 == 0!
                app.BindCharacter(charGo);
                app.SelectOutfitPreset(0);
                int leakedMeshes = 0;
                foreach (var smr in nutsSmrs)
                    if (smr.gameObject.activeSelf) leakedMeshes++;
                bool cowTailRestoredOk = cowTailGo == null || cowTailGo.activeSelf;
                bool heel2ClearedOk = heel2Idx < 0 || bodySmr.GetBlendShapeWeight(heel2Idx) < 0.5f;

                bool allOk = bootDefaultOk && nutsSwitchOk && necktieSwitchOk && bowtieRestoreOk &&
                             nbKneelBExcOk && nbKneelBRestoreOk &&
                             errShaders == 0 && matsWithTex == matsChecked && matsChecked >= 7 &&
                             totalFitChecksPassed == 3 && leakedMeshes == 0 && cowTailRestoredOk && heel2ClearedOk;

                Debug.Log(
                    $"NUTSBUNNY_STATE_DIAG: bootDefaultOk={bootDefaultOk} nutsSwitchOk={nutsSwitchOk} " +
                    $"necktieSwitchOk={necktieSwitchOk} bowtieRestoreOk={bowtieRestoreOk} " +
                    $"kneelBExcOk={nbKneelBExcOk} kneelBRestoreOk={nbKneelBRestoreOk} " +
                    $"cowTailRestoredOk={cowTailRestoredOk} heel2ClearedOk={heel2ClearedOk} " +
                    $"leakedMeshes={leakedMeshes} matsWithTex={matsWithTex}/{matsChecked} errShaders={errShaders}");

                Debug.Log(
                    "RESULT_JSON:{" +
                    $"\"ok\":{(allOk ? "true" : "false")}," +
                    $"\"bootDefaultOk\":{(bootDefaultOk ? "true" : "false")}," +
                    $"\"nutsSwitchOk\":{(nutsSwitchOk ? "true" : "false")}," +
                    $"\"necktieToggleOk\":{(necktieSwitchOk && bowtieRestoreOk ? "true" : "false")}," +
                    $"\"kneelBExcOk\":{(nbKneelBExcOk && nbKneelBRestoreOk ? "true" : "false")}," +
                    $"\"cowTailRestoredOk\":{(cowTailRestoredOk ? "true" : "false")}," +
                    $"\"heel2ClearedOk\":{(heel2ClearedOk ? "true" : "false")}," +
                    $"\"leakedMeshes\":{leakedMeshes}," +
                    $"\"matsWithTex\":{matsWithTex},\"matsTotal\":{matsChecked},\"errShaders\":{errShaders}," +
                    $"\"fitChecksPassed\":{totalFitChecksPassed},\"variants\":[{string.Join(",", variantSummaries)}]" +
                    "}");

                EditorApplication.Exit(allOk ? 0 : 1);
            }
            catch (Exception ex)
            {
                Debug.LogError($"NUTSBUNNY_DIAG_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Measures BOTH (1) exterior bust penetration (excluding Milltina_body's internal hidden ribcage-wall
        /// triangles behind the breasts and Nuts_Bunny_Body's hidden behind-breast Mekuri pocket at z &lt; 0.095m)
        /// AND (2) under-bust tuck gap (mean &amp; max distance to body in the lower-chest/under-bust band y in [0.72, 0.83])
        /// so any forward-floating under-bust shelf is immediately caught numerically!
        /// </summary>
        private static void MeasureNutsBunnyExteriorPenAndUnderBustGap(
            Transform charRoot,
            SkinnedMeshRenderer bodySmr,
            SkinnedMeshRenderer suitSmr,
            out float maxExtPenMm,
            out float underBustMeanGapMm,
            out float underBustMaxGapMm)
        {
            maxExtPenMm = 999f;
            underBustMeanGapMm = 999f;
            underBustMaxGapMm = 999f;
            if (bodySmr == null || suitSmr == null) return;

            var bodyMesh = new Mesh();
            var suitMesh = new Mesh();
            try
            {
                bodySmr.forceMatrixRecalculationPerRender = true;
                suitSmr.forceMatrixRecalculationPerRender = true;
                bodySmr.BakeMesh(bodyMesh, useScale: true);
                suitSmr.BakeMesh(suitMesh, useScale: true);
                Matrix4x4 bToW = Matrix4x4.TRS(bodySmr.transform.position, bodySmr.transform.rotation, Vector3.one);
                Matrix4x4 cToW = Matrix4x4.TRS(suitSmr.transform.position, suitSmr.transform.rotation, Vector3.one);

                Vector3[] bvRaw = bodyMesh.vertices;
                var bv = new Vector3[bvRaw.Length];
                for (int i = 0; i < bvRaw.Length; i++)
                    bv[i] = charRoot.InverseTransformPoint(bToW.MultiplyPoint3x4(bvRaw[i]));

                var tris = new List<(Vector3 a, Vector3 b, Vector3 c, Vector3 n, Vector3 cent)>(4096);
                for (int s = 0; s < bodyMesh.subMeshCount; s++)
                {
                    int[] idx = bodyMesh.GetTriangles(s);
                    for (int t = 0; t < idx.Length; t += 3)
                    {
                        Vector3 a = bv[idx[t]], b = bv[idx[t + 1]], c = bv[idx[t + 2]];
                        Vector3 cent = (a + b + c) * (1f / 3f);
                        if (Mathf.Abs(cent.x) > 0.17f || cent.y < 0.68f || cent.y > 0.98f || cent.z < 0.03f)
                            continue;
                        Vector3 n = Vector3.Cross(b - a, c - a);
                        float len = n.magnitude;
                        if (len > 1e-8f)
                            tris.Add((a, b, c, n / len, cent));
                    }
                }
                if (tris.Count == 0) return;

                maxExtPenMm = 0f;
                double gapSum = 0.0;
                int gapCnt = 0;
                underBustMaxGapMm = 0f;

                Vector3[] cv = suitMesh.vertices;
                for (int i = 0; i < cv.Length; i++)
                {
                    Vector3 cp = charRoot.InverseTransformPoint(cToW.MultiplyPoint3x4(cv[i]));
                    bool inExtBust = Mathf.Abs(cp.x) <= 0.15f && cp.y >= 0.74f && cp.y <= 0.94f && cp.z >= 0.095f;
                    bool inUnderBust = Mathf.Abs(cp.x) <= 0.12f && cp.y >= 0.72f && cp.y <= 0.83f && cp.z >= 0.06f;
                    if (!inExtBust && !inUnderBust) continue;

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
                    if (bestD2 < 0.059f * 0.059f)
                    {
                        float distMm = Mathf.Sqrt(bestD2) * 1000f;
                        if (inExtBust && bestSd < 0f)
                        {
                            float penMm = -bestSd * 1000f;
                            if (penMm > maxExtPenMm) maxExtPenMm = penMm;
                        }
                        if (inUnderBust && bestSd > 0f)
                        {
                            gapSum += distMm;
                            gapCnt++;
                            if (distMm > underBustMaxGapMm) underBustMaxGapMm = distMm;
                        }
                    }
                }
                underBustMeanGapMm = gapCnt > 0 ? (float)(gapSum / gapCnt) : 999f;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bodyMesh);
                UnityEngine.Object.DestroyImmediate(suitMesh);
            }
        }

        public static void CaptureNutsBunnyThreeVariantsPreviewBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            string outSheet1 = GetArg("-outputSheet1", "../work_unity/previews/nutsbunny_3variants_front_v01.png");
            string outSheet2 = GetArg("-outputSheet2", "../work_unity/previews/nutsbunny_cleavage_closeup_v01.png");
            string outSheet3 = GetArg("-outputSheet3", "../work_unity/previews/nutsbunny_back_and_details_v01.png");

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

                keyLightGo = new GameObject("NutsBunnyPreviewKeyLight");
                var keyL = keyLightGo.AddComponent<Light>();
                keyL.type = LightType.Directional;
                keyL.intensity = 1.18f;
                keyL.color = new Color(1.00f, 0.97f, 0.94f, 1f);
                keyL.shadows = LightShadows.None;
                keyLightGo.transform.rotation = Quaternion.Euler(26f, 162f, 0f);

                fillLightGo = new GameObject("NutsBunnyPreviewFillLight");
                var fillL = fillLightGo.AddComponent<Light>();
                fillL.type = LightType.Directional;
                fillL.intensity = 0.54f;
                fillL.color = new Color(0.88f, 0.92f, 1.00f, 1f);
                fillL.shadows = LightShadows.None;
                fillLightGo.transform.rotation = Quaternion.Euler(18f, -35f, 0f);

                camGo = new GameObject("NutsBunnyPreviewCamera");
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

                // Select Preset 2 (ナッツバニー) with clean Human ears & horns OFF so Bunny Ears stand out crisply
                app.SelectOutfitPreset(2);
                app.ToggleOutfitPartById("ear_human");
                if (app.IsOutfitPartEnabledById("horn_small")) app.ToggleOutfitPartById("horn_small");
                if (app.IsOutfitPartEnabledById("horn_big")) app.ToggleOutfitPartById("horn_big");

                PoseStandingAPose(0);
                WarmupRender(256, 256);

                // SHEET 1 (3x2): Full Body (generous framing for tall bunny ears + 5cm stiletto heels!) + Bust/Head Closeup
                int tileW = 600, tileH = 740;
                sheet1 = new Texture2D(tileW * 3, tileH * 2, TextureFormat.RGB24, false);
                var lumas = new List<float>(12);

                for (int vi = 0; vi < 3; vi++)
                {
                    PoseStandingAPose(vi);
                    Color32[] fullPx = RenderTile(
                        tileW, tileH,
                        camPos: new Vector3(0.48f, 0.72f, 3.40f),
                        lookAt: new Vector3(0.00f, 0.65f, 0.02f),
                        out float lumaFull);
                    lumas.Add(lumaFull);
                    BlitTile(sheet1, fullPx, tileW, tileH, vi * tileW, tileH);

                    Color32[] closePx = RenderTile(
                        tileW, tileH,
                        camPos: new Vector3(0.46f, 0.96f, 1.24f),
                        lookAt: new Vector3(0.00f, 0.93f, 0.05f),
                        out float lumaClose);
                    lumas.Add(lumaClose);
                    BlitTile(sheet1, closePx, tileW, tileH, vi * tileW, 0);
                }

                DrawGridDividers(sheet1, 3, 2, tileW, tileH);
                DrawHeaderBanner(sheet1, 0, tileH, tileW, tileH, "1: COW0 (NUTS BUNNY)");
                DrawHeaderBanner(sheet1, tileW, tileH, tileW, tileH, "2: COW100 (NUTS BUNNY)");
                DrawHeaderBanner(sheet1, tileW * 2, tileH, tileW, tileH, "3: PLUSXL (NUTS BUNNY)");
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
                DrawHeaderBanner(sheet2, 0, tileH, tileW, tileH, "1: COW0 LEOTARD MACRO");
                DrawHeaderBanner(sheet2, tileW, tileH, tileW, tileH, "2: COW100 LEOTARD MACRO");
                DrawHeaderBanner(sheet2, tileW * 2, tileH, tileW, tileH, "3: PLUSXL LEOTARD MACRO");
                DrawHeaderBanner(sheet2, 0, 0, tileW, tileH, "1: COW0 RUNTIME SAG+BOUNCE");
                DrawHeaderBanner(sheet2, tileW, 0, tileW, tileH, "2: COW100 RUNTIME SAG+BOUNCE");
                DrawHeaderBanner(sheet2, tileW * 2, 0, tileW, tileH, "3: PLUSXL RUNTIME SAG+BOUNCE");
                sheet2.Apply();
                File.WriteAllBytes(fullOut2, sheet2.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(sheet2);
                sheet2 = null;

                // SHEET 3 (3x1): Back View (Fluffy Fur Tail + Back Fit) | Necktie Variant (Cow100) | High-Heel Closeup
                sheet3 = new Texture2D(tileW * 3, tileH, TextureFormat.RGB24, false);

                PoseStandingAPose(2); // PlusXL Back 3/4 view
                Color32[] backPx = RenderTile(
                    tileW, tileH,
                    camPos: new Vector3(0.82f, 0.72f, -3.28f),
                    lookAt: new Vector3(0.00f, 0.65f, 0.00f),
                    out float lumaBack);
                lumas.Add(lumaBack);
                BlitTile(sheet3, backPx, tileW, tileH, 0, 0);

                // Necktie variant on Cow100
                app.ToggleOutfitPartById("necktie");
                PoseStandingAPose(1);
                Color32[] tiePx = RenderTile(
                    tileW, tileH,
                    camPos: new Vector3(0.32f, 0.90f, 1.02f),
                    lookAt: new Vector3(0.00f, 0.87f, 0.08f),
                    out float lumaTie);
                lumas.Add(lumaTie);
                BlitTile(sheet3, tiePx, tileW, tileH, tileW, 0);

                // High-Heel lower-leg/foot closeup (verifies bare feet cleanly inside stiletto pumps!)
                app.ToggleOutfitPartById("ribbon");
                PoseStandingAPose(1);
                Color32[] heelPx = RenderTile(
                    tileW, tileH,
                    camPos: new Vector3(0.42f, 0.14f, 0.56f),
                    lookAt: new Vector3(0.00f, 0.03f, 0.00f),
                    out float lumaHeel);
                lumas.Add(lumaHeel);
                BlitTile(sheet3, heelPx, tileW, tileH, tileW * 2, 0);

                DrawGridDividers(sheet3, 3, 1, tileW, tileH);
                DrawHeaderBanner(sheet3, 0, 0, tileW, tileH, "PLUSXL BACK (FUR TAIL)");
                DrawHeaderBanner(sheet3, tileW, 0, tileW, tileH, "COW100 NECKTIE VARIANT");
                DrawHeaderBanner(sheet3, tileW * 2, 0, tileW, tileH, "STILETTO HEEL FIT");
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

                Debug.Log($"NUTSBUNNY_PREVIEW_DIAG: sheet1={bytes1}B sheet2={bytes2}B sheet3={bytes3}B minTileLuma={minLuma:F1} ok={ok}");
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
                Debug.LogError($"NUTSBUNNY_PREVIEW_ERROR: {ex}");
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
