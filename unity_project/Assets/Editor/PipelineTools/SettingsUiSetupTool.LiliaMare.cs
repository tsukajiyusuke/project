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
        public const string LiliaMareRootDir = "Assets/GameCharacters/Milltina/Outfits/LiliaMare";
        public const string LiliaMareMatDir = LiliaMareRootDir + "/Materials";
        public const string LiliaMareMatSpecPath = LiliaMareMatDir + "/lilia_mare_mat_specs.json";
        public const string LiliaMareFittedFbxPath = LiliaMareRootDir + "/LiliaMare_Milltina_Fitted_v01.fbx";
        public const string LiliaMareSpringContainerName = "SpringBones_LiliaMare";

        private struct LiliaMareMeshSpec
        {
            public string srcMeshName;
            public string dstObjectName;
        }

        private static readonly LiliaMareMeshSpec[] LiliaMareMeshes =
        {
            new LiliaMareMeshSpec { srcMeshName = "E#3_Bikini_Top (Basis)", dstObjectName = "LiliaMare_Bikini_Top" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Bikini_Panty",       dstObjectName = "LiliaMare_Bikini_Panty" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Robe",               dstObjectName = "LiliaMare_Robe" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Shawl",              dstObjectName = "LiliaMare_Shawl" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Hat",                dstObjectName = "LiliaMare_Hat" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Fox_Ear",            dstObjectName = "LiliaMare_Fox_Ear" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Fox_Tail",           dstObjectName = "LiliaMare_Fox_Tail" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Fox_Tail_Flower",    dstObjectName = "LiliaMare_Fox_Tail_Flower" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Fox_Tail_Ribbon",    dstObjectName = "LiliaMare_Fox_Tail_Ribbon" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Necklace1",          dstObjectName = "LiliaMare_Necklace1" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Necklace2",          dstObjectName = "LiliaMare_Necklace2" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Arm_Frill",          dstObjectName = "LiliaMare_Arm_Frill" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Arm_Ribbon_Strap",   dstObjectName = "LiliaMare_Arm_Ribbon_Strap" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Arm_Rope",           dstObjectName = "LiliaMare_Arm_Rope" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Bracelet1",          dstObjectName = "LiliaMare_Bracelet1" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Bracelet2",          dstObjectName = "LiliaMare_Bracelet2" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Chain_Waist",        dstObjectName = "LiliaMare_Chain_Waist" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Leg_L",              dstObjectName = "LiliaMare_Leg_L" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Leg_R",              dstObjectName = "LiliaMare_Leg_R" },
            new LiliaMareMeshSpec { srcMeshName = "E#3_Shoes",              dstObjectName = "LiliaMare_Shoes" }
        };

        private static readonly (string srcRootName, string milltinaParentBoneName)[] LiliaMareBoneAttachments =
        {
            ("E#3_Hat_Root",                 "Head"),
            ("E#3_Fox_Ear_Root",             "Head"),
            ("E#3_Robe_Frill_Root_R",        "Lower_arm_R"),
            ("E#3_Robe_Ribbon_Root_R",       "Lower_arm_R"),
            ("E#3_Bracelet2_Root",           "Lower_arm_R"),
            ("E#3_Arm_Ribbon_Strap_Root",    "Upper_arm_R"),
            ("E#3.Shawl_Root_R",             "Upper_arm_R"),
            ("E#3_Robe_Frill_Root_L",        "Lower_arm_L"),
            ("E#3_Robe_Ribbon_Root_L",       "Lower_arm_L"),
            ("E#3_Arm_Frill_Root",           "Upper_arm_L"),
            ("E#3.Shawl_Root_L",             "Upper_arm_L"),
            ("E#3.Jacket_Root",              "Chest"),
            ("E#3_Necklace2_Root",           "Chest"),
            ("E#3_Necklace1_Root",           "Chest"),
            ("E#3_Bikini_Top_Ribbon_Root",   "Chest"),
            ("E#3_Bikini_Neck_Ribbon_Root",  "Chest"),
            ("E#3_Bikini_Spine_Ribbon_Root", "Spine"),
            ("E#3_Shoes_Root_L",             "lower_leg_L"),
            ("E#3_Shoes_Root_R",             "lower_leg_R"),
            ("E#3_Leg_Ribbon_Root",          "Upper_leg_R"),
            ("E#3_Tail_Riboon_Root",         "Hips"),
            ("E#3_Bikini_Panty_Root",        "Hips"),
            ("E#3_Fox_Tail_Root",            "Hips"),
            ("E#3_Waist_Chain_Root",         "Hips"),
            ("E#3_Waist_Shell_Root",         "Hips")
        };

        #region Graft Lilia Mare Outfit to Milltina_Base.prefab

        public static void GraftLiliaMareOutfitToMilltinaBaseBatch()
        {
            string basePrefabPath = GetArg("-basePrefab", "Assets/GameCharacters/Milltina/Milltina_Base.prefab");
            string fbxPath = GetArg("-fbxPath", LiliaMareFittedFbxPath);
            try
            {
                string summary = GraftLiliaMareOutfitToMilltinaBase(basePrefabPath, fbxPath);
                Debug.Log("RESULT_JSON:" + summary);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"LILIAMARE_GRAFT_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        public static string GraftLiliaMareOutfitToMilltinaBase(
            string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab",
            string fbxPath = LiliaMareFittedFbxPath)
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var modelImp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (modelImp == null)
                throw new FileNotFoundException($"Lilia Mare FBX not found at '{fbxPath}'.");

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

            var matsByName = BuildLiliaMareMaterials(out int matsTotal, out int matsWithTex, out int errShaders);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbxAsset == null)
                throw new InvalidOperationException($"Failed to load Lilia Mare FBX '{fbxPath}'.");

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

                // Idempotent cleanup of prior Lilia Mare meshes, bone trees, and SpringBone containers
                for (int mi = 0; mi < LiliaMareMeshes.Length; mi++)
                {
                    Transform existing = prefabRoot.transform.Find(LiliaMareMeshes[mi].dstObjectName);
                    if (existing != null) UnityEngine.Object.DestroyImmediate(existing.gameObject);
                }
                for (int bi = 0; bi < LiliaMareBoneAttachments.Length; bi++)
                {
                    string rootName = LiliaMareBoneAttachments[bi].srcRootName;
                    if (millBoneMap.TryGetValue(rootName, out Transform oldRoot) && oldRoot != null)
                        UnityEngine.Object.DestroyImmediate(oldRoot.gameObject);
                }
                Transform oldSp = secondaryRoot.Find(LiliaMareSpringContainerName);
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

                    var srcToDstBones = new Dictionary<Transform, Transform>(512);
                    var dstE3ByName = new Dictionary<string, Transform>(StringComparer.Ordinal);

                    for (int ai = 0; ai < LiliaMareBoneAttachments.Length; ai++)
                    {
                        var (srcRootName, parentBoneName) = LiliaMareBoneAttachments[ai];
                        if (!srcBoneByName.TryGetValue(srcRootName, out Transform srcRoot) || srcRoot == null)
                            throw new InvalidOperationException($"Missing Lilia Mare extra bone root '{srcRootName}' in FBX.");
                        if (!millBoneMap.TryGetValue(parentBoneName, out Transform dstParent) &&
                            !millBoneMapCI.TryGetValue(parentBoneName, out dstParent))
                            throw new InvalidOperationException($"Missing Milltina parent bone '{parentBoneName}' for '{srcRootName}'.");

                        Transform cloned = CloneBoneHierarchyPreservingWorldTransform(srcRoot, dstParent, srcToDstBones);
                        foreach (var ct in cloned.GetComponentsInChildren<Transform>(true))
                            if (ct != null && !dstE3ByName.ContainsKey(ct.name))
                                dstE3ByName[ct.name] = ct;
                        graftedBoneTrees++;
                    }

                    var smrByName = new Dictionary<string, SkinnedMeshRenderer>(StringComparer.OrdinalIgnoreCase);
                    foreach (var s in srcInst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (s != null && !smrByName.ContainsKey(s.gameObject.name))
                            smrByName[s.gameObject.name] = s;

                    for (int mi = 0; mi < LiliaMareMeshes.Length; mi++)
                    {
                        LiliaMareMeshSpec ms = LiliaMareMeshes[mi];
                        if (!smrByName.TryGetValue(ms.srcMeshName, out SkinnedMeshRenderer srcSmr) || srcSmr.sharedMesh == null)
                            throw new InvalidOperationException($"Expected Lilia Mare mesh '{ms.srcMeshName}' missing in '{fbxPath}'.");

                        var dstGo = new GameObject(ms.dstObjectName);
                        dstGo.transform.SetParent(prefabRoot.transform, worldPositionStays: false);
                        dstGo.transform.localPosition = Vector3.zero;
                        dstGo.transform.localRotation = Quaternion.identity;
                        dstGo.transform.localScale = Vector3.one;

                        var dstSmr = dstGo.AddComponent<SkinnedMeshRenderer>();
                        dstSmr.sharedMesh = srcSmr.sharedMesh;
                        dstSmr.localBounds = new Bounds(new Vector3(0f, 0.75f, 0f), new Vector3(1.8f, 1.8f, 1.8f));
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
                                Debug.LogWarning($"LILIAMARE_GRAFT_WARN: mesh={ms.dstObjectName} missingBone='{sb.name}'");
                                dstBones[bi] = dstSmr.rootBone;
                            }
                        }
                        if (missingBones > 0)
                            Debug.LogWarning($"LILIAMARE_GRAFT_WARN: mesh={ms.dstObjectName} totalMissingBones={missingBones}");
                        dstSmr.bones = dstBones;

                        Material[] srcMats = srcSmr.sharedMaterials;
                        int subCount = srcSmr.sharedMesh.subMeshCount;
                        var dstMats = new Material[subCount];
                        for (int si = 0; si < subCount; si++)
                        {
                            string slotName = (srcMats != null && si < srcMats.Length && srcMats[si] != null) ? srcMats[si].name : string.Empty;
                            dstMats[si] = ResolveLiliaMareSlotMaterial(ms.srcMeshName, slotName, matsByName);
                        }
                        dstSmr.sharedMaterials = dstMats;

                        dstGo.SetActive(false);
                        graftedMeshes++;
                    }

                    // Build calibrated VRMSpringBones inside SpringBones_LiliaMare (inactive until Preset 4)
                    var spGo = new GameObject(LiliaMareSpringContainerName);
                    spGo.transform.SetParent(secondaryRoot, worldPositionStays: false);

                    // Fox Ear & Fox Tail springs start disabled and are gated strictly by fox_ear / fox_tail chips on Preset 4
                    createdSprings += AddOutfitSpringBone(spGo, "LiliaMare_FoxEar", dstE3ByName,
                        CollectDirectChildNames(dstE3ByName, "E#3_Fox_Ear_Root"),
                        stiffness: 1.50f, drag: 0.48f, gravity: 0.02f, hitRadius: 0.010f,
                        outfitColliders.headOnly, startEnabled: false);

                    createdSprings += AddOutfitSpringBone(spGo, "LiliaMare_FoxTail", dstE3ByName,
                        CombineStringArrays(
                            CollectDirectChildNames(dstE3ByName, "E#3_Fox_Tail_Root"),
                            CollectDirectChildNames(dstE3ByName, "E#3_Tail_Riboon_Root")),
                        stiffness: 0.85f, drag: 0.50f, gravity: 0.08f, hitRadius: 0.020f,
                        outfitColliders.torsoAndHips, startEnabled: false);

                    // Robe flowing panels
                    createdSprings += AddOutfitSpringBone(spGo, "LiliaMare_Robe", dstE3ByName,
                        CollectDirectChildNames(dstE3ByName, "E#3.Jacket_Root"),
                        stiffness: 1.05f, drag: 0.54f, gravity: 0.14f, hitRadius: 0.018f,
                        outfitColliders.hipsAndLegs, startEnabled: true);

                    // Shawl flowing ribbons
                    createdSprings += AddOutfitSpringBone(spGo, "LiliaMare_Shawl", dstE3ByName,
                        CombineStringArrays(
                            CollectDirectChildNames(dstE3ByName, "E#3.Shawl_Root_L"),
                            CollectDirectChildNames(dstE3ByName, "E#3.Shawl_Root_R")),
                        stiffness: 1.10f, drag: 0.54f, gravity: 0.16f, hitRadius: 0.012f,
                        outfitColliders.torsoAndHips, startEnabled: true);

                    // Hat ribbons & soft brim sway
                    createdSprings += AddOutfitSpringBone(spGo, "LiliaMare_Hat", dstE3ByName,
                        CollectDirectChildNames(dstE3ByName, "E#3_Hat_Root"),
                        stiffness: 1.55f, drag: 0.52f, gravity: 0.04f, hitRadius: 0.008f,
                        outfitColliders.headOnly, startEnabled: true);

                    // Small bikini / sleeve / waist ribbons & charms
                    createdSprings += AddOutfitSpringBone(spGo, "LiliaMare_Ribbons", dstE3ByName,
                        CombineStringArrays(
                            CollectDirectChildNames(dstE3ByName, "E#3_Bikini_Top_Ribbon_Root"),
                            CollectDirectChildNames(dstE3ByName, "E#3_Bikini_Neck_Ribbon_Root"),
                            CollectDirectChildNames(dstE3ByName, "E#3_Bikini_Spine_Ribbon_Root"),
                            CollectDirectChildNames(dstE3ByName, "E#3_Bikini_Panty_Root"),
                            CollectDirectChildNames(dstE3ByName, "E#3_Robe_Ribbon_Root_L"),
                            CollectDirectChildNames(dstE3ByName, "E#3_Robe_Ribbon_Root_R"),
                            CollectDirectChildNames(dstE3ByName, "E#3_Waist_Chain_Root"),
                            CollectDirectChildNames(dstE3ByName, "E#3_Waist_Shell_Root")),
                        stiffness: 1.35f, drag: 0.54f, gravity: 0.08f, hitRadius: 0.005f,
                        Array.Empty<VRMSpringBoneColliderGroup>(), startEnabled: true);

                    spGo.SetActive(false);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(srcInst);
                }

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                Debug.Log($"LILIAMARE_GRAFT_DIAG: meshes={graftedMeshes}/{LiliaMareMeshes.Length} boneTrees={graftedBoneTrees}/{LiliaMareBoneAttachments.Length} springs={createdSprings} matsWithTex={matsWithTex}/{matsTotal} errShaders={errShaders}");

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

        private static string[] CollectDirectChildNames(Dictionary<string, Transform> map, string parentName)
        {
            if (!map.TryGetValue(parentName, out Transform parent) || parent == null)
                return Array.Empty<string>();
            var list = new List<string>(parent.childCount);
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform c = parent.GetChild(i);
                if (c != null) list.Add(c.name);
            }
            return list.ToArray();
        }

        private static string[] CombineStringArrays(params string[][] arrays)
        {
            int total = 0;
            for (int i = 0; i < arrays.Length; i++)
                if (arrays[i] != null) total += arrays[i].Length;
            var res = new string[total];
            int idx = 0;
            for (int i = 0; i < arrays.Length; i++)
            {
                if (arrays[i] == null) continue;
                Array.Copy(arrays[i], 0, res, idx, arrays[i].Length);
                idx += arrays[i].Length;
            }
            return res;
        }

        private static Material ResolveLiliaMareSlotMaterial(
            string srcMeshName,
            string slotMatName,
            Dictionary<string, Material> matsByName)
        {
            string key;
            if (slotMatName.IndexOf("UV1", StringComparison.OrdinalIgnoreCase) >= 0) key = "LiliaMare_UV1_Ivory";
            else if (slotMatName.IndexOf("UV2", StringComparison.OrdinalIgnoreCase) >= 0) key = "LiliaMare_UV2_Ivory";
            else if (slotMatName.IndexOf("UV3", StringComparison.OrdinalIgnoreCase) >= 0) key = "LiliaMare_UV3_Ivory";
            else if (slotMatName.IndexOf("UV4", StringComparison.OrdinalIgnoreCase) >= 0) key = "LiliaMare_UV4_Ivory";
            else if (slotMatName.IndexOf("UV5", StringComparison.OrdinalIgnoreCase) >= 0) key = "LiliaMare_UV5_Ivory";
            else if (slotMatName.IndexOf("UV6", StringComparison.OrdinalIgnoreCase) >= 0) key = "LiliaMare_UV6_Ivory";
            else if (slotMatName.IndexOf("Metal", StringComparison.OrdinalIgnoreCase) >= 0) key = "LiliaMare_Metal_Gold";
            else if (slotMatName.IndexOf("Pearl", StringComparison.OrdinalIgnoreCase) >= 0)
                key = string.Equals(srcMeshName, "E#3_Necklace1", StringComparison.OrdinalIgnoreCase)
                    ? "LiliaMare_Pearl_Gold"
                    : "LiliaMare_Pearl";
            else if (slotMatName.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0) key = "LiliaMare_Glass_Blue";
            else if (slotMatName.IndexOf("Jewel", StringComparison.OrdinalIgnoreCase) >= 0) key = "LiliaMare_Gem";
            else throw new InvalidOperationException($"Unmapped Lilia Mare material slot '{slotMatName}' on mesh '{srcMeshName}'.");

            if (!matsByName.TryGetValue(key, out Material m) || m == null)
                throw new InvalidOperationException($"Missing built Lilia Mare material '{key}' for '{srcMeshName}'.");
            return m;
        }

        private static Dictionary<string, Material> BuildLiliaMareMaterials(
            out int matsTotal, out int matsWithTex, out int errShaders)
        {
            matsTotal = 0;
            matsWithTex = 0;
            errShaders = 0;

            string specFullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", LiliaMareMatSpecPath));
            if (!File.Exists(specFullPath))
                throw new FileNotFoundException($"Lilia Mare material spec JSON not found: '{specFullPath}'.");

            string jsonText = File.ReadAllText(specFullPath, Encoding.UTF8);
            var specFile = JsonUtility.FromJson<LunabelleMatSpecsFile>(jsonText);
            if (specFile == null || specFile.materials == null || specFile.materials.Length == 0)
                throw new InvalidOperationException("Failed to parse lilia_mare_mat_specs.json.");

            EnsureAssetFolder(LiliaMareMatDir);

            Material templateOpaque = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameCharacters/Milltina/Materials/Milltina_Costume_Black.mat");
            Material templateTrans = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameCharacters/Milltina/Materials/Milltina_Hair_Alpha.mat");
            Shader shOpaque = Shader.Find("Hidden/lilSSRT/RTAO/OpaqueOutline") ?? (templateOpaque != null ? templateOpaque.shader : Shader.Find("lilToon"));
            Shader shCutout = Shader.Find("Hidden/lilSSRT/RTAO/CutoutOutline") ?? Shader.Find("Hidden/lilToonCutoutOutline") ?? shOpaque;
            Shader shGpzOpaque = Shader.Find("Hidden/GPZ_lilSSRT/OpaqueOutline") ?? shOpaque;
            Shader shTrans = Shader.Find("Hidden/lilSSRT/TransparentOutline") ?? (templateTrans != null ? templateTrans.shader : Shader.Find("Hidden/lilToonTransparent"));

            var rtPosX = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/+X.renderTexture");
            var rtNegX = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-X.renderTexture");
            var rtPosZ = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/+Z.renderTexture");
            var rtNegZ = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-Z.renderTexture");
            var rtNegY = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-Y.renderTexture");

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
                bool isCutout = string.Equals(entry.shaderKind, "cutout", StringComparison.OrdinalIgnoreCase);
                bool isGlass = string.Equals(entry.name, "LiliaMare_Glass_Blue", StringComparison.OrdinalIgnoreCase);
                bool isGem = string.Equals(entry.name, "LiliaMare_Gem", StringComparison.OrdinalIgnoreCase);
                bool useGpzCloth = string.Equals(entry.name, "LiliaMare_UV3_Ivory", StringComparison.OrdinalIgnoreCase);
                bool isTrans = isGlass;

                Shader targetShader = useGpzCloth ? shGpzOpaque
                    : (isTrans ? shTrans : (isCutout ? shCutout : shOpaque));

                string matPath = $"{LiliaMareMatDir}/{entry.name}.mat";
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

                if (isGlass)
                {
                    // Clean translucent sky-blue glass bangle (RTX 50 safe lilSSRT Transparent + Glossy MatCap)
                    if (mat.HasProperty("_Color")) mat.SetColor("_Color", new Color(0.55f, 0.84f, 1.00f, 0.42f));
                    if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
                    if (mat.HasProperty("_AlphaMaskMode")) mat.SetFloat("_AlphaMaskMode", 0f);
                    if (mat.HasProperty("_UseShadow")) mat.SetFloat("_UseShadow", 0f);
                    if (mat.HasProperty("_UseMatCap")) mat.SetFloat("_UseMatCap", 1f);
                    if (mat.HasProperty("_MatCapBlendMode")) mat.SetFloat("_MatCapBlendMode", 1f);
                    if (mat.HasProperty("_MatCapBlend")) mat.SetFloat("_MatCapBlend", 0.72f);
                    if (mat.HasProperty("_MatCapColor")) mat.SetColor("_MatCapColor", new Color(0.85f, 0.96f, 1.00f, 0.75f));
                    if (mat.HasProperty("_UseRim")) mat.SetFloat("_UseRim", 1f);
                    if (mat.HasProperty("_RimColor")) mat.SetColor("_RimColor", new Color(0.78f, 0.94f, 1.00f, 0.80f));
                    if (mat.HasProperty("_OutlineWidth")) mat.SetFloat("_OutlineWidth", 0f);
                    if (entry.textures != null)
                    {
                        for (int ti = 0; ti < entry.textures.Length; ti++)
                        {
                            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(entry.textures[ti].assetPath);
                            if (tex != null && mat.HasProperty("_MatCapTex"))
                                mat.SetTexture("_MatCapTex", tex);
                        }
                    }
                }
                else if (isGem)
                {
                    // Sparkling crystal gem via lilSSRT Opaque + Gem 10 MatCap (zero GrabPass / RTX 50 TDR risk)
                    if (mat.HasProperty("_Color")) mat.SetColor("_Color", new Color(0.72f, 0.88f, 1.00f, 1.00f));
                    if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
                    if (mat.HasProperty("_UseShadow")) mat.SetFloat("_UseShadow", 0f);
                    if (mat.HasProperty("_UseMatCap")) mat.SetFloat("_UseMatCap", 1f);
                    if (mat.HasProperty("_MatCapBlendMode")) mat.SetFloat("_MatCapBlendMode", 0f);
                    if (mat.HasProperty("_MatCapBlend")) mat.SetFloat("_MatCapBlend", 1.0f);
                    if (mat.HasProperty("_MatCapColor")) mat.SetColor("_MatCapColor", new Color(1.00f, 1.00f, 1.00f, 1.00f));
                    if (mat.HasProperty("_UseRim")) mat.SetFloat("_UseRim", 1f);
                    if (mat.HasProperty("_RimColor")) mat.SetColor("_RimColor", new Color(0.85f, 0.96f, 1.00f, 0.90f));
                    if (mat.HasProperty("_OutlineWidth")) mat.SetFloat("_OutlineWidth", 0.02f);
                    if (entry.textures != null)
                    {
                        for (int ti = 0; ti < entry.textures.Length; ti++)
                        {
                            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(entry.textures[ti].assetPath);
                            if (tex != null && mat.HasProperty("_MatCapTex"))
                                mat.SetTexture("_MatCapTex", tex);
                        }
                    }
                }
                else
                {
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
                }

                // Unified Milltina lilSSRT lighting spec (RTAO ON for Opaque/Cutout, OFF for Transparent)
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

        #region Runtime 3-Variant Lilia Mare Diagnosis & Preview Capture

        public static void DiagnoseLiliaMareThreeVariantsBatch()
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

                // 1) Boot Default integrity (Preset 0 active, >=5 outfit presets populated, all LiliaMare_* OFF, fox_ear/fox_tail NOT available)
                bool bootDefaultOk =
                    app.ActiveOutfitPresetIndex == 0 &&
                    app.PopulatedOutfitPresetCount >= 5 &&
                    !app.IsOutfitPartAvailableById("fox_ear") &&
                    !app.IsOutfitPartAvailableById("fox_tail") &&
                    !app.ToggleOutfitPartById("fox_ear") &&
                    !app.ToggleOutfitPartById("fox_tail");

                var lmSmrs = new List<SkinnedMeshRenderer>(24);
                SkinnedMeshRenderer bodySmr = null;
                foreach (var smr in charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == null) continue;
                    if (string.Equals(smr.gameObject.name, "Milltina_body", StringComparison.OrdinalIgnoreCase))
                        bodySmr = smr;
                    if (smr.gameObject.name.StartsWith("LiliaMare_", StringComparison.OrdinalIgnoreCase))
                    {
                        lmSmrs.Add(smr);
                        if (smr.gameObject.activeSelf) bootDefaultOk = false;
                    }
                }

                // 2) Switch to Preset 4 (リリアマーレ)
                app.SelectOutfitPreset(4);
                var topGo = charGo.transform.Find("LiliaMare_Bikini_Top")?.gameObject;
                var robeGo = charGo.transform.Find("LiliaMare_Robe")?.gameObject;
                var foxEarGo = charGo.transform.Find("LiliaMare_Fox_Ear")?.gameObject;
                var foxTailGo = charGo.transform.Find("LiliaMare_Fox_Tail")?.gameObject;
                var cowEarGo = charGo.transform.Find("Milltina_cow_ears")?.gameObject;
                var cowTailGo = charGo.transform.Find("Milltina_cow_tail")?.gameObject;

                int heel1Idx = bodySmr != null && bodySmr.sharedMesh != null ? bodySmr.sharedMesh.GetBlendShapeIndex("Foot_heel") : -1;
                int heel2Idx = bodySmr != null && bodySmr.sharedMesh != null ? bodySmr.sharedMesh.GetBlendShapeIndex("Foot_heel2") : -1;
                int pantyIdx = bodySmr != null && bodySmr.sharedMesh != null ? bodySmr.sharedMesh.GetBlendShapeIndex("Panty_squeeze") : -1;

                bool lmSwitchOk =
                    app.ActiveOutfitPresetIndex == 4 &&
                    app.IsOutfitPartAvailableById("fox_ear") &&
                    app.IsOutfitPartAvailableById("fox_tail") &&
                    !app.IsOutfitPartAvailableById("ear_cat") &&
                    !app.IsOutfitPartAvailableById("cattail") &&
                    !app.IsOutfitPartAvailableById("bunny_ear") &&
                    !app.IsOutfitPartAvailableById("bunny_tail") &&
                    app.IsOutfitPartEnabledById("tops") &&
                    app.IsOutfitPartEnabledById("inner") &&
                    app.IsOutfitPartEnabledById("bolero") &&
                    app.IsOutfitPartEnabledById("cape") &&
                    app.IsOutfitPartEnabledById("hat") &&
                    app.IsOutfitPartEnabledById("choker") &&
                    app.IsOutfitPartEnabledById("cuffs") &&
                    app.IsOutfitPartEnabledById("belt") &&
                    app.IsOutfitPartEnabledById("shoes") &&
                    !app.IsOutfitPartEnabledById("fox_ear") &&
                    !app.IsOutfitPartEnabledById("fox_tail") &&
                    topGo != null && topGo.activeSelf &&
                    robeGo != null && robeGo.activeSelf &&
                    heel1Idx >= 0 && bodySmr.GetBlendShapeWeight(heel1Idx) > 99f &&
                    (heel2Idx < 0 || bodySmr.GetBlendShapeWeight(heel2Idx) < 0.5f) &&
                    pantyIdx >= 0 && bodySmr.GetBlendShapeWeight(pantyIdx) > 99f;

                // Test Fox Ear & Fox Tail exclusive toggling ONLY on Preset 4
                app.ToggleOutfitPartById("fox_ear");
                app.ToggleOutfitPartById("fox_tail");
                bool foxToggleOk =
                    app.IsOutfitPartEnabledById("fox_ear") &&
                    !app.IsOutfitPartEnabledById("ear_cow") &&
                    app.IsOutfitPartEnabledById("fox_tail") &&
                    !app.IsOutfitPartEnabledById("cowtail") &&
                    foxEarGo != null && foxEarGo.activeSelf &&
                    foxTailGo != null && foxTailGo.activeSelf &&
                    (cowEarGo == null || !cowEarGo.activeSelf) &&
                    (cowTailGo == null || !cowTailGo.activeSelf);

                // Verify Kneel B forced tops OFF + lock + restore
                app.SetSceneTopsForcedOff(true);
                bool kneelBLockOk =
                    app.IsTopsForcedOffByScene &&
                    app.IsOutfitPartLockedDisabled("tops") &&
                    !app.IsOutfitPartEnabledById("tops") &&
                    topGo != null && !topGo.activeSelf &&
                    robeGo != null && robeGo.activeSelf &&
                    !app.ToggleOutfitPartById("tops");
                app.SetSceneTopsForcedOff(false);
                bool kneelBRestoreOk =
                    !app.IsTopsForcedOffByScene &&
                    app.IsOutfitPartEnabledById("tops") &&
                    topGo != null && topGo.activeSelf;

                // Material/shader completeness across ALL 20 active Lilia Mare renderers (with fox ear/tail ON)
                int matsChecked = 0, matsWithTex = 0, errShaders = 0;
                foreach (var smr in lmSmrs)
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
                    app.SelectOutfitPreset(4);

                    var stLmSmrs = new List<SkinnedMeshRenderer>(24);
                    SkinnedMeshRenderer stBodySmr = null;
                    foreach (var s in standingInst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (s == null) continue;
                        if (string.Equals(s.gameObject.name, "Milltina_body", StringComparison.OrdinalIgnoreCase)) stBodySmr = s;
                        if (s.gameObject.name.StartsWith("LiliaMare_", StringComparison.OrdinalIgnoreCase)) stLmSmrs.Add(s);
                    }

                    var stSoftBody = standingInst.GetComponentInChildren<SoftBodyBreastController>(true);
                    var topSmr = FindSmr(stLmSmrs, "LiliaMare_Bikini_Top");
                    var robeSmr = FindSmr(stLmSmrs, "LiliaMare_Robe");

                    for (int vi = 0; vi < 3; vi++)
                    {
                        app.SelectBodyVariant(vi, allowBlackout: false);

                        int fitActiveCount = 0;
                        foreach (var lsmr in stLmSmrs)
                        {
                            if (lsmr.sharedMesh == null) continue;
                            int idx = lsmr.sharedMesh.GetBlendShapeIndex(fitBsNames[vi]);
                            if (idx >= 0 && lsmr.GetBlendShapeWeight(idx) > 99f)
                                fitActiveCount++;
                        }

                        float bodyChestMaxZ = MeasureSmrChestFrontMaxZ(standingInst.transform, stBodySmr, 0.72f, 0.96f);
                        float topChestMaxZ = MeasureSmrChestFrontMaxZ(standingInst.transform, topSmr, 0.72f, 0.96f);
                        float topClearMm = (topChestMaxZ - bodyChestMaxZ) * 1000f;
                        float staticExtPenMm = MeasureLiliaMareExteriorCupPenMm(standingInst.transform, stBodySmr, topSmr);
                        float robePenMm = MeasureLiliaMareExteriorCupPenMm(standingInst.transform, stBodySmr, robeSmr);

                        float runtimeSagPenMm = 0f;
                        float runtimeBouncePenMm = 0f;
                        float runtimeBounceUpPenMm = 0f;
                        if (stSoftBody != null)
                        {
                            for (int step = 0; step < 90; step++)
                                stSoftBody.StepSoftBody(1f / 60f);
                            runtimeSagPenMm = MeasureLiliaMareExteriorCupPenMm(standingInst.transform, stBodySmr, topSmr);

                            if (stSoftBody.breastLeft != null && stSoftBody.breastRight != null)
                            {
                                Vector3 pL = stSoftBody.breastLeft.localPosition;
                                Vector3 pR = stSoftBody.breastRight.localPosition;
                                Quaternion rL = stSoftBody.breastLeft.localRotation;
                                Quaternion rR = stSoftBody.breastRight.localRotation;

                                stSoftBody.breastLeft.localPosition = pL + new Vector3(0f, -0.012f, 0f);
                                stSoftBody.breastRight.localPosition = pR + new Vector3(0f, -0.012f, 0f);
                                stSoftBody.breastLeft.localRotation = Quaternion.Euler(10f, 0f, 0f) * rL;
                                stSoftBody.breastRight.localRotation = Quaternion.Euler(10f, 0f, 0f) * rR;
                                runtimeBouncePenMm = MeasureLiliaMareExteriorCupPenMm(standingInst.transform, stBodySmr, topSmr);

                                stSoftBody.breastLeft.localPosition = pL + new Vector3(0f, +0.010f, 0f);
                                stSoftBody.breastRight.localPosition = pR + new Vector3(0f, +0.010f, 0f);
                                stSoftBody.breastLeft.localRotation = Quaternion.Euler(-12f, 0f, 0f) * rL;
                                stSoftBody.breastRight.localRotation = Quaternion.Euler(-12f, 0f, 0f) * rR;
                                runtimeBounceUpPenMm = MeasureLiliaMareExteriorCupPenMm(standingInst.transform, stBodySmr, topSmr);

                                stSoftBody.breastLeft.localPosition = pL;
                                stSoftBody.breastRight.localPosition = pR;
                                stSoftBody.breastLeft.localRotation = rL;
                                stSoftBody.breastRight.localRotation = rR;
                            }
                        }

                        bool vOk = fitActiveCount >= 3 && bodyChestMaxZ > 0.10f &&
                                   topClearMm >= 1.5f && topClearMm <= 12.0f &&
                                   staticExtPenMm <= 1.5f && robePenMm <= 1.5f &&
                                   runtimeSagPenMm <= 2.5f && runtimeBouncePenMm <= 2.5f && runtimeBounceUpPenMm <= 2.5f;
                        if (vOk) totalFitChecksPassed++;

                        Debug.Log(
                            $"LILIAMARE_FIT_DIAG: variant={vNames[vi]} fitBsActive={fitActiveCount} " +
                            $"bodyMaxZ={bodyChestMaxZ:F4} topMaxZ={topChestMaxZ:F4} (clear={topClearMm:+0.00;-0.00}mm, " +
                            $"extPen={staticExtPenMm:F2}mm, robePen={robePenMm:F2}mm, " +
                            $"runtimeSagPen={runtimeSagPenMm:F2}mm, bounceDownPen={runtimeBouncePenMm:F2}mm, bounceUpPen={runtimeBounceUpPenMm:F2}mm) ok={vOk}");

                        variantSummaries.Add(
                            $"{{\"variant\":\"{vNames[vi]}\",\"fitBsActive\":{fitActiveCount}," +
                            $"\"bodyMaxZ\":{bodyChestMaxZ.ToString("F4", CultureInfo.InvariantCulture)}," +
                            $"\"topMaxZ\":{topChestMaxZ.ToString("F4", CultureInfo.InvariantCulture)}," +
                            $"\"topClearMm\":{topClearMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"clothMaxPenMm\":{staticExtPenMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"robePenMm\":{robePenMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"runtimeSagPenMm\":{runtimeSagPenMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"runtimeBouncePenMm\":{runtimeBouncePenMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                            $"\"runtimeBounceUpPenMm\":{runtimeBounceUpPenMm.ToString("F2", CultureInfo.InvariantCulture)},\"ok\":{(vOk ? "true" : "false")}}}");
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(standingInst);
                }

                // 4) Switch from Preset 4 (with Fox Ear/Tail ON) back to Preset 0:
                //    verify 0 leaked Lilia Mare meshes (INCLUDING Fox Ear/Tail!) and default Cow Ear + Cow Tail cleanly restored!
                app.BindCharacter(charGo);
                app.SelectOutfitPreset(4);
                app.ToggleOutfitPartById("fox_ear");
                app.ToggleOutfitPartById("fox_tail");
                app.SelectOutfitPreset(0);
                int leakedMeshes = 0;
                foreach (var smr in lmSmrs)
                    if (smr.gameObject.activeSelf) leakedMeshes++;
                bool defaultTraitsRestoredOk =
                    app.IsOutfitPartEnabledById("ear_cow") &&
                    app.IsOutfitPartEnabledById("cowtail") &&
                    !app.IsOutfitPartAvailableById("fox_ear") &&
                    !app.IsOutfitPartAvailableById("fox_tail") &&
                    (foxEarGo == null || !foxEarGo.activeSelf) &&
                    (foxTailGo == null || !foxTailGo.activeSelf) &&
                    (cowEarGo == null || cowEarGo.activeSelf) &&
                    (cowTailGo == null || cowTailGo.activeSelf);

                bool allOk = bootDefaultOk && lmSwitchOk && foxToggleOk && kneelBLockOk && kneelBRestoreOk &&
                             defaultTraitsRestoredOk && errShaders == 0 && matsWithTex == matsChecked && matsChecked >= 30 &&
                             totalFitChecksPassed == 3 && leakedMeshes == 0;

                Debug.Log(
                    $"LILIAMARE_STATE_DIAG: bootDefaultOk={bootDefaultOk} lmSwitchOk={lmSwitchOk} foxToggleOk={foxToggleOk} " +
                    $"kneelBLockOk={kneelBLockOk} kneelBRestoreOk={kneelBRestoreOk} defaultTraitsRestoredOk={defaultTraitsRestoredOk} " +
                    $"leakedMeshes={leakedMeshes} matsWithTex={matsWithTex}/{matsChecked} errShaders={errShaders}");

                Debug.Log(
                    "RESULT_JSON:{" +
                    $"\"ok\":{(allOk ? "true" : "false")}," +
                    $"\"bootDefaultOk\":{(bootDefaultOk ? "true" : "false")}," +
                    $"\"lmSwitchOk\":{(lmSwitchOk ? "true" : "false")}," +
                    $"\"foxScopedOk\":{(foxToggleOk && defaultTraitsRestoredOk ? "true" : "false")}," +
                    $"\"kneelBLockOk\":{(kneelBLockOk && kneelBRestoreOk ? "true" : "false")}," +
                    $"\"leakedMeshes\":{leakedMeshes}," +
                    $"\"matsWithTex\":{matsWithTex},\"matsTotal\":{matsChecked},\"errShaders\":{errShaders}," +
                    $"\"fitChecksPassed\":{totalFitChecksPassed},\"variants\":[{string.Join(",", variantSummaries)}]" +
                    "}");

                EditorApplication.Exit(allOk ? 0 : 1);
            }
            catch (Exception ex)
            {
                Debug.LogError($"LILIAMARE_DIAG_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static float MeasureLiliaMareExteriorCupPenMm(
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

                // Identify Breast_* bone indices on Milltina_body so hidden ribcage culling ONLY skips
                // interior Chest-only triangles behind the breast dome (brW < 0.05 & facing +Z),
                // preserving the real outer lateral breast wall (brW >= 0.05 or outward-facing |n.x|).
                var bodyBws = bodySmr.sharedMesh != null ? bodySmr.sharedMesh.boneWeights : null;
                var bodyBones = bodySmr.bones;
                var bodyBrIdx = new HashSet<int>();
                if (bodyBones != null)
                {
                    for (int bi = 0; bi < bodyBones.Length; bi++)
                        if (bodyBones[bi] != null && bodyBones[bi].name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0)
                            bodyBrIdx.Add(bi);
                }
                bool hasBodyBrW = bodyBrIdx.Count > 0 && bodyBws != null && bodyBws.Length == bv.Length;

                var tris = new List<(Vector3 a, Vector3 b, Vector3 c, Vector3 n, Vector3 cent)>(4096);
                for (int s = 0; s < bodyMesh.subMeshCount; s++)
                {
                    int[] idx = bodyMesh.GetTriangles(s);
                    for (int t = 0; t < idx.Length; t += 3)
                    {
                        int i0 = idx[t], i1 = idx[t + 1], i2 = idx[t + 2];
                        Vector3 a = bv[i0], b = bv[i1], c = bv[i2];
                        Vector3 cent = (a + b + c) * (1f / 3f);
                        if (Mathf.Abs(cent.x) > 0.17f || cent.y < 0.68f || cent.y > 0.98f || cent.z < 0.02f)
                            continue;
                        Vector3 n = Vector3.Cross(b - a, c - a);
                        float len = n.magnitude;
                        if (len <= 1e-8f) continue;
                        n /= len;
                        if (cent.y >= 0.75f && cent.y <= 0.93f && Mathf.Abs(cent.x) >= 0.02f && Mathf.Abs(cent.x) <= 0.13f && cent.z < 0.095f)
                        {
                            float triBrW = 0f;
                            if (hasBodyBrW)
                            {
                                var w0 = bodyBws[i0]; var w1 = bodyBws[i1]; var w2 = bodyBws[i2];
                                triBrW = (
                                    (bodyBrIdx.Contains(w0.boneIndex0) ? w0.weight0 : 0f) + (bodyBrIdx.Contains(w0.boneIndex1) ? w0.weight1 : 0f) +
                                    (bodyBrIdx.Contains(w0.boneIndex2) ? w0.weight2 : 0f) + (bodyBrIdx.Contains(w0.boneIndex3) ? w0.weight3 : 0f) +
                                    (bodyBrIdx.Contains(w1.boneIndex0) ? w1.weight0 : 0f) + (bodyBrIdx.Contains(w1.boneIndex1) ? w1.weight1 : 0f) +
                                    (bodyBrIdx.Contains(w1.boneIndex2) ? w1.weight2 : 0f) + (bodyBrIdx.Contains(w1.boneIndex3) ? w1.weight3 : 0f) +
                                    (bodyBrIdx.Contains(w2.boneIndex0) ? w2.weight0 : 0f) + (bodyBrIdx.Contains(w2.boneIndex1) ? w2.weight1 : 0f) +
                                    (bodyBrIdx.Contains(w2.boneIndex2) ? w2.weight2 : 0f) + (bodyBrIdx.Contains(w2.boneIndex3) ? w2.weight3 : 0f)
                                ) * (1f / 3f);
                            }
                            if (triBrW < 0.05f && n.z > 0.25f)
                            {
                                long key = ((long)(Mathf.RoundToInt(cent.x / 0.015f) + 1000) << 20) | (long)(Mathf.RoundToInt(cent.y / 0.015f) + 1000);
                                if (frontZ.TryGetValue(key, out float fz) && cent.z < fz - 0.028f)
                                    continue;
                            }
                        }
                        tris.Add((a, b, c, n, cent));
                    }
                }
                if (tris.Count == 0) return 999f;

                // Exclude hidden Chest-locked ribcage back-band (z < 0.095m & breastW < 0.25) when measuring exterior cup penetration
                var clothBws = clothSmr.sharedMesh != null ? clothSmr.sharedMesh.boneWeights : null;
                var clothBones = clothSmr.bones;
                var brIdx = new HashSet<int>();
                if (clothBones != null)
                {
                    for (int bi = 0; bi < clothBones.Length; bi++)
                        if (clothBones[bi] != null && clothBones[bi].name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0)
                            brIdx.Add(bi);
                }
                bool isBikiniTop = brIdx.Count > 0 && clothBws != null && clothBws.Length == clothMesh.vertexCount;

                float maxPenMm = 0f;
                Vector3 worstPt = Vector3.zero;
                float worstWb = 0f;
                Vector3[] cv = clothMesh.vertices;
                for (int i = 0; i < cv.Length; i++)
                {
                    Vector3 cp = charRoot.InverseTransformPoint(cToW.MultiplyPoint3x4(cv[i]));
                    if (Mathf.Abs(cp.x) > 0.16f || cp.y < 0.72f || cp.y > 0.96f || cp.z < 0.03f)
                        continue;
                    float wb = 0f;
                    if (isBikiniTop)
                    {
                        var bw = clothBws[i];
                        wb = (brIdx.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                           + (brIdx.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                           + (brIdx.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                           + (brIdx.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wb < 0.25f) continue;
                    }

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
                        if (penMm > maxPenMm)
                        {
                            maxPenMm = penMm;
                            worstPt = cp;
                            worstWb = wb;
                        }
                    }
                }
                if (maxPenMm > 1.5f)
                    Debug.Log($"LILIAMARE_WORST_PEN: mesh={clothSmr.name} pen={maxPenMm:F2}mm pt=({worstPt.x:F3},{worstPt.y:F3},{worstPt.z:F3}) wb={worstWb:F2}");
                return maxPenMm;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bodyMesh);
                UnityEngine.Object.DestroyImmediate(clothMesh);
            }
        }

        public static void CaptureLiliaMareThreeVariantsPreviewBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            string outSheet1 = GetArg("-outputSheet1", "../work_unity/previews/lilia_mare_3variants_front_v01.png");
            string outSheet2 = GetArg("-outputSheet2", "../work_unity/previews/lilia_mare_bust_sag_macro_v01.png");
            string outSheet3 = GetArg("-outputSheet3", "../work_unity/previews/lilia_mare_back_and_details_v01.png");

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

                keyLightGo = new GameObject("LiliaMarePreviewKeyLight");
                var keyL = keyLightGo.AddComponent<Light>();
                keyL.type = LightType.Directional;
                keyL.intensity = 1.18f;
                keyL.color = new Color(1.00f, 0.97f, 0.94f, 1f);
                keyL.shadows = LightShadows.None;
                keyLightGo.transform.rotation = Quaternion.Euler(26f, 162f, 0f);

                fillLightGo = new GameObject("LiliaMarePreviewFillLight");
                var fillL = fillLightGo.AddComponent<Light>();
                fillL.type = LightType.Directional;
                fillL.intensity = 0.54f;
                fillL.color = new Color(0.88f, 0.92f, 1.00f, 1f);
                fillL.shadows = LightShadows.None;
                fillLightGo.transform.rotation = Quaternion.Euler(18f, -35f, 0f);

                camGo = new GameObject("LiliaMarePreviewCamera");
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

                // Select Preset 4 (リリアマーレ) + showcase Fox Ears & Fox Tail ON (and hide cow horns so Fox Ears + Summer Hat stand out cleanly)
                app.SelectOutfitPreset(4);
                app.ToggleOutfitPartById("fox_ear");
                app.ToggleOutfitPartById("fox_tail");
                if (app.IsOutfitPartEnabledById("horn_small")) app.ToggleOutfitPartById("horn_small");
                if (app.IsOutfitPartEnabledById("horn_big")) app.ToggleOutfitPartById("horn_big");

                PoseStandingAPose(0);
                WarmupRender(256, 256);

                // SHEET 1 (3x2): Full Body + Upper Bust/Hat/Robe Closeup across Cow0 / Cow100 / PlusXL
                int tileW = 600, tileH = 740;
                sheet1 = new Texture2D(tileW * 3, tileH * 2, TextureFormat.RGB24, false);
                var lumas = new List<float>(12);

                for (int vi = 0; vi < 3; vi++)
                {
                    PoseStandingAPose(vi);
                    Color32[] fullPx = RenderTile(
                        tileW, tileH,
                        camPos: new Vector3(0.50f, 0.72f, 3.45f),
                        lookAt: new Vector3(0.00f, 0.65f, 0.02f),
                        out float lumaFull);
                    lumas.Add(lumaFull);
                    BlitTile(sheet1, fullPx, tileW, tileH, vi * tileW, tileH);

                    Color32[] closePx = RenderTile(
                        tileW, tileH,
                        camPos: new Vector3(0.46f, 0.96f, 1.32f),
                        lookAt: new Vector3(0.00f, 0.92f, 0.05f),
                        out float lumaClose);
                    lumas.Add(lumaClose);
                    BlitTile(sheet1, closePx, tileW, tileH, vi * tileW, 0);
                }

                DrawGridDividers(sheet1, 3, 2, tileW, tileH);
                DrawHeaderBanner(sheet1, 0, tileH, tileW, tileH, "1: COW0 (LILIA MARE)");
                DrawHeaderBanner(sheet1, tileW, tileH, tileW, tileH, "2: COW100 (LILIA MARE)");
                DrawHeaderBanner(sheet1, tileW * 2, tileH, tileW, tileH, "3: PLUSXL (LILIA MARE)");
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

                // SHEET 3 (3x1): Back View (Robe + Flower Fox Tail) | Fox Ear + Summer Hat Detail | Heeled Sandals & Leg Ribbons
                sheet3 = new Texture2D(tileW * 3, tileH, TextureFormat.RGB24, false);

                PoseStandingAPose(2); // PlusXL Back 3/4 view (shows robe + flowing floral fox tail)
                Color32[] backPx = RenderTile(
                    tileW, tileH,
                    camPos: new Vector3(1.10f, 0.72f, -3.55f),
                    lookAt: new Vector3(0.00f, 0.64f, -0.10f),
                    out float lumaBack);
                lumas.Add(lumaBack);
                BlitTile(sheet3, backPx, tileW, tileH, 0, 0);

                // Fox Ears + Wide-Brim Hat + Necklaces closeup on Cow100
                PoseStandingAPose(1);
                Color32[] hatPx = RenderTile(
                    tileW, tileH,
                    camPos: new Vector3(-0.48f, 1.18f, 1.18f),
                    lookAt: new Vector3(0.00f, 1.08f, 0.02f),
                    out float lumaHat);
                lumas.Add(lumaHat);
                BlitTile(sheet3, hatPx, tileW, tileH, tileW, 0);

                // Sandals + Ankle/Thigh Ribbons closeup
                PoseStandingAPose(1);
                Color32[] shoesPx = RenderTile(
                    tileW, tileH,
                    camPos: new Vector3(0.46f, 0.24f, 0.96f),
                    lookAt: new Vector3(0.00f, 0.16f, 0.00f),
                    out float lumaShoes);
                lumas.Add(lumaShoes);
                BlitTile(sheet3, shoesPx, tileW, tileH, tileW * 2, 0);

                DrawGridDividers(sheet3, 3, 1, tileW, tileH);
                DrawHeaderBanner(sheet3, 0, 0, tileW, tileH, "PLUSXL BACK (FOX TAIL)");
                DrawHeaderBanner(sheet3, tileW, 0, tileW, tileH, "FOX EAR AND HAT DETAIL");
                DrawHeaderBanner(sheet3, tileW * 2, 0, tileW, tileH, "SANDALS AND LEG RIBBON");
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

                Debug.Log($"LILIAMARE_PREVIEW_DIAG: sheet1={bytes1}B sheet2={bytes2}B sheet3={bytes3}B minTileLuma={minLuma:F1} ok={ok}");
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
                Debug.LogError($"LILIAMARE_PREVIEW_ERROR: {ex}");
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
