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
        public const string LunabelleRootDir = "Assets/GameCharacters/Milltina/Outfits/Lunabelle";
        public const string LunabelleTexDir = LunabelleRootDir + "/Textures";
        public const string LunabelleMatDir = LunabelleRootDir + "/Materials";
        public const string LunabelleMatSpecPath = LunabelleMatDir + "/lunabelle_mat_specs.json";
        public const string LunabelleFittedFbxPath = LunabelleRootDir + "/Lunabelle_Milltina_Fitted_v01.fbx";
        public const string LunabelleSpringContainerName = "SpringBones_Lunabelle";
        public const string CatTraitsSpringContainerName = "SpringBones_CatTraits";

        private static readonly string[] DefaultPopulatedOutfitPresetLabels =
        {
            "デフォルト",
            "ルナベル",
            "ナッツバニー",
            "ウィッチ",
            "リリアマーレ"
        };

        private struct LunabelleMeshSpec
        {
            public string srcMeshName;
            public string dstObjectName;
            public bool isCatTrait;
            public bool defaultOnInPreset;
        }

        private static readonly LunabelleMeshSpec[] LunabelleMeshes =
        {
            new LunabelleMeshSpec { srcMeshName = "E#2_Bolero",               dstObjectName = "Lunabelle_Bolero",               defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Maid_Top",             dstObjectName = "Lunabelle_Maid_Top",             defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Apron_Top",            dstObjectName = "Lunabelle_Apron_Top",            defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Apron_Bottom",         dstObjectName = "Lunabelle_Apron_Bottom",         defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Apron_Bottom_Ribbon",  dstObjectName = "Lunabelle_Apron_Bottom_Ribbon",  defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_NameCard",             dstObjectName = "Lunabelle_NameCard",             defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Skirt",                dstObjectName = "Lunabelle_Skirt",                defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Panty",                dstObjectName = "Lunabelle_Panty",                defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Stocking",             dstObjectName = "Lunabelle_Stocking",             defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Garter",               dstObjectName = "Lunabelle_Garter",               defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Heel",                 dstObjectName = "Lunabelle_Heel",                 defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Neck_Collar",          dstObjectName = "Lunabelle_Neck_Collar",          defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Sleeve_Belt",          dstObjectName = "Lunabelle_Sleeve_Belt",          defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Waist_Belt",           dstObjectName = "Lunabelle_Waist_Belt",           defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Waist_Ribbon",         dstObjectName = "Lunabelle_Waist_Ribbon",         defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Hairband",             dstObjectName = "Lunabelle_Hairband",             defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Head_Ribbon",          dstObjectName = "Lunabelle_Head_Ribbon",          defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_HairPin",              dstObjectName = "Lunabelle_HairPin",              defaultOnInPreset = true  },
            new LunabelleMeshSpec { srcMeshName = "E#2_Glasses",              dstObjectName = "Lunabelle_Glasses",              defaultOnInPreset = false },
            new LunabelleMeshSpec { srcMeshName = "E#2_Neko_Ear",             dstObjectName = "Lunabelle_Neko_Ear",             isCatTrait = true, defaultOnInPreset = false },
            new LunabelleMeshSpec { srcMeshName = "E#2_Neko_Tail",            dstObjectName = "Lunabelle_Neko_Tail",            isCatTrait = true, defaultOnInPreset = false }
        };

        private static readonly (string e2RootName, string milltinaParentBoneName)[] LunabelleBoneAttachments =
        {
            ("E#2_HairPin_Root",          "Head"),
            ("E#2_Glasses_Root",          "Head"),
            ("E#2_Hairband_Root",         "Head"),
            ("E#2_Neko_Ear_Root",         "Head"),
            ("E#2_Neck_Collar_Root",      "Neck"),
            ("E#2_Bolero_Ribbon_Root_R",  "Lower_arm_R"),
            ("E#2_Sleeve_Belt_Root_R",    "Upper_arm_R"),
            ("E#2_Apron_Frill_Root_R",    "Shoulder_R"),
            ("E#2_Bolero_Ribbon_Root_L",  "Lower_arm_L"),
            ("E#2_Sleeve_Belt_Root_L",    "Upper_arm_L"),
            ("E#2_Apron_Frill_Root_L",    "Shoulder_L"),
            ("E#2_Maid_Top_Ribbon_Root.L","Breast_L"),
            ("E#2_NameCard_Root",         "Breast_L"),
            ("E#2_Maid_Top_Ribbon_Root.R","Breast_R"),
            ("E#2_Waist_Ribbon_Root",     "Spine"),
            ("E#2_Neko_Tail_Root",        "Spine"),
            ("E#2_Heel_Front_Ribbon_A_L", "Toe_L"),
            ("E#2_Heel_Front_Ribbon_B_L", "Toe_L"),
            ("E#2_Heel_Ribbon_L",         "lower_leg_L"),
            ("E#2_Garter_Ribbon_Root_L",  "Upper_leg_L"),
            ("E#2_Heel_Front_Ribbon_A_R", "Toe_R"),
            ("E#2_Heel_Front_Ribbon_B_R", "Toe_R"),
            ("E#2_Heel_Ribbon_R",         "lower_leg_R"),
            ("E#2_Garter_Ribbon_Root_R",  "Upper_leg_R"),
            ("E#2_Skirt_Root",            "Hips")
        };

        #region Export True 3-Variant Unity Body Surfaces for Exact Blender Fitting

        /// <summary>
        /// Exports Milltina_body's true Unity-skinned meshes for all 3 body variants (Cow0, Cow100, PlusXL)
        /// plus exact bone world matrices so Blender can bake 0.00mm-aligned Fit_Cow0/Fit_Cow100/Fit_PlusXL shape keys.
        /// </summary>
        public static void ExportMilltinaThreeBodySurfacesBatch()
        {
            string basePrefabPath = GetArg("-basePrefab", "Assets/GameCharacters/Milltina/Milltina_Base.prefab");
            string outDir = GetArg("-outDir", "../work_blender/lunabelle_inspect/unity_surfaces");
            try
            {
                string fullOutDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outDir));
                Directory.CreateDirectory(fullOutDir);

                GameObject prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(basePrefabPath);
                if (prefabAsset == null)
                    throw new FileNotFoundException($"Base prefab not found: {basePrefabPath}");

                GameObject inst = UnityEngine.Object.Instantiate(prefabAsset);
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                inst.transform.localScale = Vector3.one;

                try
                {
                    var softBody = inst.GetComponent<SoftBodyBreastController>();
                    if (softBody == null)
                        throw new InvalidOperationException("SoftBodyBreastController missing on Milltina_Base.");

                    SkinnedMeshRenderer bodySmr = null;
                    foreach (var s in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (s != null && string.Equals(s.gameObject.name, "Milltina_body", StringComparison.OrdinalIgnoreCase))
                        {
                            bodySmr = s;
                            break;
                        }
                    }
                    if (bodySmr == null)
                        throw new InvalidOperationException("Milltina_body SkinnedMeshRenderer missing.");

                    // Capture canonical bone world matrices for Breast/Chest/Spine/Head/Neck/Legs
                    string[] trackedBones =
                    {
                        "Hips", "Spine", "Chest", "Neck", "Head",
                        "Shoulder_L", "Shoulder_R", "Upper_arm_L", "Upper_arm_R",
                        "Lower_arm_L", "Lower_arm_R",
                        "Breast_L", "Breast_L.001", "Breast_L.002",
                        "Breast_R", "Breast_R.001", "Breast_R.002",
                        "Upper_leg_L", "Upper_leg_R", "lower_leg_L", "lower_leg_R",
                        "Foot_L", "Foot_R", "Toe_L", "Toe_R"
                    };
                    var boneLookup = new Dictionary<string, Transform>(StringComparer.Ordinal);
                    foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                    {
                        if (t != null && !boneLookup.ContainsKey(t.name))
                            boneLookup[t.name] = t;
                    }

                    // Export exact neutral rest Milltina body (all breast BlendShapes = 0, rest bone pose)
                    // so Blender can compute exact 1-to-1 smooth body-transfer RBF warps (rest -> cow0/cow100/plusxl)
                    softBody.SetBodyShape(MilltinaNoBraBodyShape.NoBra_Big100_Cow0, reinitializeRest: true);
                    Mesh sharedBodyMesh = bodySmr.sharedMesh;
                    if (sharedBodyMesh != null)
                    {
                        for (int bi = 0; bi < sharedBodyMesh.blendShapeCount; bi++)
                        {
                            string bsn = sharedBodyMesh.GetBlendShapeName(bi);
                            if (bsn.IndexOf("breast", StringComparison.OrdinalIgnoreCase) >= 0)
                                bodySmr.SetBlendShapeWeight(bi, 0f);
                        }
                    }
                    SetSmrBlendShapeIfExists(bodySmr, "Foot_heel", 100f);
                    SetSmrBlendShapeIfExists(bodySmr, "Panty_squeeze", 100f);
                    SetSmrBlendShapeIfExists(bodySmr, "Sock_squeeze", 100f);
                    SetSmrBlendShapeIfExists(bodySmr, "Shrink_Sock_on", 100f);
                    SetSmrBlendShapeIfExists(bodySmr, "Garters_squeeze", 100f);
                    bodySmr.updateWhenOffscreen = true;
                    bodySmr.forceMatrixRecalculationPerRender = true;
                    var bakedRest = new Mesh();
                    bodySmr.BakeMesh(bakedRest, useScale: true);
                    Matrix4x4 restSmrToWorld = Matrix4x4.TRS(bodySmr.transform.position, bodySmr.transform.rotation, Vector3.one);
                    WriteMeshAsObjUnityCoords(bakedRest, restSmrToWorld, Path.Combine(fullOutDir, "body_rest.obj"));
                    UnityEngine.Object.DestroyImmediate(bakedRest);

                    var shapes = new (string tag, MilltinaNoBraBodyShape shape)[]
                    {
                        ("cow0",   MilltinaNoBraBodyShape.NoBra_Big100_Cow0),
                        ("cow100", MilltinaNoBraBodyShape.NoBra_Big100_Cow100),
                        ("plusxl", MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL)
                    };

                    var metaSb = new StringBuilder();
                    metaSb.Append("{\n  \"variants\": {\n");

                    for (int vi = 0; vi < shapes.Length; vi++)
                    {
                        var (tag, shape) = shapes[vi];
                        softBody.SetBodyShape(shape, reinitializeRest: true);

                        // Apply the exact same standard coupled outfit blendshapes active when dressed
                        SetSmrBlendShapeIfExists(bodySmr, "Foot_heel", 100f);
                        SetSmrBlendShapeIfExists(bodySmr, "Panty_squeeze", 100f);
                        SetSmrBlendShapeIfExists(bodySmr, "Sock_squeeze", 100f);
                        SetSmrBlendShapeIfExists(bodySmr, "Shrink_Sock_on", 100f);
                        SetSmrBlendShapeIfExists(bodySmr, "Garters_squeeze", 100f);

                        // Force exact Unity bone matrices and skinning bake
                        bodySmr.updateWhenOffscreen = true;
                        bodySmr.forceMatrixRecalculationPerRender = true;
                        var baked = new Mesh();
                        bodySmr.BakeMesh(baked, useScale: true);

                        Matrix4x4 smrToWorld = Matrix4x4.TRS(bodySmr.transform.position, bodySmr.transform.rotation, Vector3.one);
                        string objPath = Path.Combine(fullOutDir, $"body_{tag}.obj");
                        WriteMeshAsObjUnityCoords(baked, smrToWorld, objPath);

                        Vector3[] verts = baked.vertices;
                        Vector3 bMin = new Vector3(1e9f, 1e9f, 1e9f);
                        Vector3 bMax = new Vector3(-1e9f, -1e9f, -1e9f);
                        for (int k = 0; k < verts.Length; k++)
                        {
                            Vector3 wp = smrToWorld.MultiplyPoint3x4(verts[k]);
                            bMin = Vector3.Min(bMin, wp);
                            bMax = Vector3.Max(bMax, wp);
                        }
                        UnityEngine.Object.DestroyImmediate(baked);

                        Debug.Log($"OUTFIT_SURFACE_EXPORT: variant={tag} verts={verts.Length} boundsMin=({bMin.x:F4},{bMin.y:F4},{bMin.z:F4}) boundsMax=({bMax.x:F4},{bMax.y:F4},{bMax.z:F4})");

                        metaSb.Append($"    \"{tag}\": {{\n");
                        metaSb.Append($"      \"obj\": \"body_{tag}.obj\",\n");
                        metaSb.Append("      \"bones\": {\n");
                        int writtenB = 0;
                        for (int bi = 0; bi < trackedBones.Length; bi++)
                        {
                            string bn = trackedBones[bi];
                            if (!boneLookup.TryGetValue(bn, out Transform bt) || bt == null) continue;
                            if (writtenB > 0) metaSb.Append(",\n");
                            Matrix4x4 m = bt.localToWorldMatrix;
                            metaSb.Append($"        \"{bn}\": [");
                            for (int r = 0; r < 4; r++)
                                for (int c = 0; c < 4; c++)
                                    metaSb.Append((r == 0 && c == 0 ? "" : ",") + m[r, c].ToString("G9", CultureInfo.InvariantCulture));
                            metaSb.Append("]");
                            writtenB++;
                        }
                        metaSb.Append("\n      }\n    }");
                        if (vi < shapes.Length - 1) metaSb.Append(",");
                        metaSb.Append("\n");
                    }

                    metaSb.Append("  }\n}\n");
                    string metaPath = Path.Combine(fullOutDir, "body_variants_meta.json");
                    File.WriteAllText(metaPath, metaSb.ToString(), new UTF8Encoding(false));

                    Debug.Log($"RESULT_JSON:{{\"ok\":true,\"outDir\":\"{EscapeJson(fullOutDir)}\",\"variants\":3}}");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(inst);
                }
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"OUTFIT_SURFACE_EXPORT_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static void SetSmrBlendShapeIfExists(SkinnedMeshRenderer smr, string name, float value)
        {
            if (smr == null || smr.sharedMesh == null) return;
            int idx = smr.sharedMesh.GetBlendShapeIndex(name);
            if (idx >= 0) smr.SetBlendShapeWeight(idx, value);
        }

        private static void WriteMeshAsObjUnityCoords(Mesh mesh, Matrix4x4 toWorld, string outPath)
        {
            var sb = new StringBuilder(mesh.vertexCount * 36);
            Vector3[] verts = mesh.vertices;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 wp = toWorld.MultiplyPoint3x4(verts[i]);
                // Write exact Unity world coords (X, Y, Z); Blender importer script applies exact axis mapping
                sb.Append("v ")
                  .Append(wp.x.ToString("G9", CultureInfo.InvariantCulture)).Append(' ')
                  .Append(wp.y.ToString("G9", CultureInfo.InvariantCulture)).Append(' ')
                  .Append(wp.z.ToString("G9", CultureInfo.InvariantCulture)).Append('\n');
            }
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                int[] tris = mesh.GetTriangles(s);
                for (int i = 0; i < tris.Length; i += 3)
                {
                    sb.Append("f ")
                      .Append(tris[i] + 1).Append(' ')
                      .Append(tris[i + 1] + 1).Append(' ')
                      .Append(tris[i + 2] + 1).Append('\n');
                }
            }
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
        }

        #endregion

        #region Build Lunabelle lilSSRT Materials & Graft to Milltina_Base.prefab

        [Serializable]
        private class LunabelleMatSpecsFile
        {
            public LunabelleMatSpecEntry[] materials;
        }

        [Serializable]
        private class LunabelleMatSpecEntry
        {
            public string name;
            public string origName;
            public string shaderKind;
            public LunabelleTexSpecEntry[] textures;
            public LunabelleFloatPair[] floatList;
            public LunabelleColorPair[] colorList;
        }

        [Serializable]
        private class LunabelleTexSpecEntry
        {
            public string prop;
            public string assetPath;
            public bool isNormal;
            public bool isLinear;
            public float[] scale;
            public float[] offset;
        }

        [Serializable]
        private class LunabelleFloatPair
        {
            public string key;
            public float value;
        }

        [Serializable]
        private class LunabelleColorPair
        {
            public string key;
            public float r, g, b, a;
        }

        public static void GraftLunabelleOutfitToMilltinaBaseBatch()
        {
            string basePrefabPath = GetArg("-basePrefab", "Assets/GameCharacters/Milltina/Milltina_Base.prefab");
            string fbxPath = GetArg("-fbxPath", LunabelleFittedFbxPath);
            try
            {
                string summary = GraftLunabelleOutfitToMilltinaBase(basePrefabPath, fbxPath);
                Debug.Log("RESULT_JSON:" + summary);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"LUNABELLE_GRAFT_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        public static string GraftLunabelleOutfitToMilltinaBase(
            string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab",
            string fbxPath = LunabelleFittedFbxPath)
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // 1) Configure FBX importer (preserve material names for exact slot matching!)
            var modelImp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (modelImp == null)
                throw new FileNotFoundException($"Lunabelle FBX not found at '{fbxPath}'.");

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

            // 2) Build all 11 lilSSRT materials from JSON spec
            var matsByName = BuildLunabelleMaterials(out int matsTotal, out int matsWithTex, out int errShaders);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbxAsset == null)
                throw new InvalidOperationException($"Failed to load Lunabelle FBX '{fbxPath}'.");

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

                // Remove old grafted Lunabelle bone roots, meshes, and spring containers for idempotency
                for (int i = 0; i < LunabelleBoneAttachments.Length; i++)
                {
                    if (millBoneMapCI.TryGetValue(LunabelleBoneAttachments[i].milltinaParentBoneName, out Transform parentBone) && parentBone != null)
                    {
                        Transform oldSub = parentBone.Find(LunabelleBoneAttachments[i].e2RootName);
                        if (oldSub != null) UnityEngine.Object.DestroyImmediate(oldSub.gameObject);
                    }
                }
                for (int i = 0; i < LunabelleMeshes.Length; i++)
                {
                    Transform oldMeshT = prefabRoot.transform.Find(LunabelleMeshes[i].dstObjectName);
                    if (oldMeshT != null) UnityEngine.Object.DestroyImmediate(oldMeshT.gameObject);
                }
                Transform oldOutfitSp = secondaryRoot.Find(LunabelleSpringContainerName);
                if (oldOutfitSp != null) UnityEngine.Object.DestroyImmediate(oldOutfitSp.gameObject);
                Transform oldCatSp = secondaryRoot.Find(CatTraitsSpringContainerName);
                if (oldCatSp != null) UnityEngine.Object.DestroyImmediate(oldCatSp.gameObject);

                // Ensure UpperLeg / Hips colliders exist for clean skirt & cat-tail anti-clipping
                var outfitColliders = EnsureLunabelleBodyColliders(millBoneMapCI);

                GameObject srcInst = UnityEngine.Object.Instantiate(fbxAsset);
                srcInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                srcInst.transform.localScale = Vector3.one;
                try
                {
                    // Clone all 25 E#2_* accessory/skirt/cat-ear/cat-tail bone subtrees under Milltina's matching bones
                    var srcToDstBones = new Dictionary<Transform, Transform>(512);
                    var dstE2ByName = new Dictionary<string, Transform>(StringComparer.Ordinal);

                    for (int i = 0; i < LunabelleBoneAttachments.Length; i++)
                    {
                        string e2RootName = LunabelleBoneAttachments[i].e2RootName;
                        string parentBoneName = LunabelleBoneAttachments[i].milltinaParentBoneName;
                        Transform srcRoot = FindDescendantByName(srcInst.transform, e2RootName);
                        if (srcRoot == null)
                        {
                            Debug.LogWarning($"LUNABELLE_GRAFT_WARN: Bone root '{e2RootName}' not found in FBX.");
                            continue;
                        }
                        if (!millBoneMapCI.TryGetValue(parentBoneName, out Transform dstParent) || dstParent == null)
                        {
                            Debug.LogWarning($"LUNABELLE_GRAFT_WARN: Milltina parent bone '{parentBoneName}' not found.");
                            continue;
                        }
                        Transform cloned = CloneBoneHierarchyPreservingWorldTransform(srcRoot, dstParent, srcToDstBones);
                        foreach (var ct in cloned.GetComponentsInChildren<Transform>(true))
                            if (ct != null && !dstE2ByName.ContainsKey(ct.name))
                                dstE2ByName[ct.name] = ct;
                        graftedBoneTrees++;
                    }

                    // Graft all 21 SkinnedMeshRenderers
                    SkinnedMeshRenderer[] instSmrs = srcInst.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    var smrByName = new Dictionary<string, SkinnedMeshRenderer>(StringComparer.OrdinalIgnoreCase);
                    foreach (var s in instSmrs)
                        if (s != null && !smrByName.ContainsKey(s.gameObject.name))
                            smrByName[s.gameObject.name] = s;

                    for (int mi = 0; mi < LunabelleMeshes.Length; mi++)
                    {
                        LunabelleMeshSpec ms = LunabelleMeshes[mi];
                        if (!smrByName.TryGetValue(ms.srcMeshName, out SkinnedMeshRenderer srcSmr) || srcSmr.sharedMesh == null)
                            throw new InvalidOperationException($"Expected Lunabelle mesh '{ms.srcMeshName}' missing in '{fbxPath}'.");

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

                        // Map rootBone
                        if (srcSmr.rootBone != null && srcToDstBones.TryGetValue(srcSmr.rootBone, out Transform mappedRoot))
                            dstSmr.rootBone = mappedRoot;
                        else if (srcSmr.rootBone != null && millBoneMapCI.TryGetValue(srcSmr.rootBone.name, out Transform millRoot))
                            dstSmr.rootBone = millRoot;
                        else if (millBoneMapCI.TryGetValue("Hips", out Transform hipsT))
                            dstSmr.rootBone = hipsT;

                        // Map all skinning bones (E#2_* cloned bones OR Milltina core bones)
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
                            Debug.LogWarning($"LUNABELLE_GRAFT_WARN: mesh={ms.dstObjectName} missingBones={missingBones}");
                        dstSmr.bones = dstBones;

                        // Assign exact lilSSRT materials matched by FBX slot material name
                        Material[] srcMats = srcSmr.sharedMaterials;
                        int subCount = srcSmr.sharedMesh.subMeshCount;
                        var dstMats = new Material[subCount];
                        for (int si = 0; si < subCount; si++)
                        {
                            string slotMatName = (si < srcMats.Length && srcMats[si] != null) ? srcMats[si].name : string.Empty;
                            dstMats[si] = ResolveLunabelleSlotMaterial(ms.srcMeshName, slotMatName, matsByName);
                        }
                        dstSmr.sharedMaterials = dstMats;

                        // Start inactive on Milltina_Base (Default Preset 0 & Default Cow Ears/Tail stay active at boot)
                        dstGo.SetActive(false);
                        graftedMeshes++;
                    }

                    // Build calibrated VRMSpringBones in 2 isolated containers:
                    //  1) SpringBones_CatTraits (Cat Ears & Cat Tail — toggled with persistent traits)
                    //  2) SpringBones_Lunabelle (Skirt, Apron Frills, Ribbons, Collar — toggled with Outfit Preset 1)
                    createdSprings += BuildLunabelleSpringBones(secondaryRoot, dstE2ByName, outfitColliders);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(srcInst);
                }

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                Debug.Log($"LUNABELLE_GRAFT_DIAG: meshes={graftedMeshes}/21 boneTrees={graftedBoneTrees}/{LunabelleBoneAttachments.Length} springs={createdSprings} matsWithTex={matsWithTex}/{matsTotal} errShaders={errShaders}");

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

        private static Dictionary<string, Material> BuildLunabelleMaterials(
            out int matsTotal, out int matsWithTex, out int errShaders)
        {
            matsTotal = 0;
            matsWithTex = 0;
            errShaders = 0;

            string specFullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", LunabelleMatSpecPath));
            if (!File.Exists(specFullPath))
                throw new FileNotFoundException($"Lunabelle material spec JSON not found: '{specFullPath}'.");

            string jsonText = File.ReadAllText(specFullPath, Encoding.UTF8);
            var specFile = JsonUtility.FromJson<LunabelleMatSpecsFile>(jsonText);
            if (specFile == null || specFile.materials == null || specFile.materials.Length == 0)
                throw new InvalidOperationException("Failed to parse lunabelle_mat_specs.json.");

            EnsureAssetFolder(LunabelleMatDir);

            Material templateOpaque = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameCharacters/Milltina/Materials/Milltina_Costume_Black.mat");
            Material templateTrans = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameCharacters/Milltina/Materials/Milltina_Hair_Alpha.mat");
            Shader shOpaque = Shader.Find("Hidden/lilSSRT/RTAO/OpaqueOutline") ?? (templateOpaque != null ? templateOpaque.shader : Shader.Find("lilToon"));
            Shader shTrans = Shader.Find("Hidden/lilSSRT/TransparentOutline") ?? (templateTrans != null ? templateTrans.shader : Shader.Find("Hidden/lilToonTransparent"));
            Shader shGpzOpaque = Shader.Find("Hidden/GPZ_lilSSRT/OpaqueOutline") ?? shOpaque;
            Shader shGpzTrans = Shader.Find("Hidden/GPZ_lilSSRT/TransparentOutline") ?? shTrans;

            var rtPosX = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/+X.renderTexture");
            var rtNegX = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-X.renderTexture");
            var rtPosZ = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/+Z.renderTexture");
            var rtNegZ = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-Z.renderTexture");
            var rtNegY = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-Y.renderTexture");

            // First configure all referenced texture importers cleanly
            var configuredTex = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < specFile.materials.Length; i++)
            {
                var entry = specFile.materials[i];
                if (entry.textures == null) continue;
                for (int ti = 0; ti < entry.textures.Length; ti++)
                {
                    var ts = entry.textures[ti];
                    if (string.IsNullOrEmpty(ts.assetPath) || configuredTex.Contains(ts.assetPath)) continue;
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

            for (int i = 0; i < specFile.materials.Length; i++)
            {
                var entry = specFile.materials[i];
                string matPath = $"{LunabelleMatDir}/{entry.name}.mat";
                bool isGlass = string.Equals(entry.shaderKind, "glass", StringComparison.OrdinalIgnoreCase);
                bool isTrans = isGlass || string.Equals(entry.shaderKind, "transparent", StringComparison.OrdinalIgnoreCase);
                bool useGpzCloth = string.Equals(entry.name, "Lunabelle_UV2_BW", StringComparison.OrdinalIgnoreCase) ||
                                   string.Equals(entry.name, "Lunabelle_UV3_BW", StringComparison.OrdinalIgnoreCase) ||
                                   string.Equals(entry.name, "Lunabelle_NameCard_BW", StringComparison.OrdinalIgnoreCase);
                Shader targetShader = useGpzCloth ? (isTrans ? shGpzTrans : shGpzOpaque) : (isTrans ? shTrans : shOpaque);

                Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null)
                {
                    mat = templateOpaque != null ? new Material(templateOpaque) : new Material(targetShader);
                    mat.name = entry.name;
                    AssetDatabase.CreateAsset(mat, matPath);
                }

                // Reset clean baseline from template so stale properties never linger
                if (templateOpaque != null)
                    mat.CopyPropertiesFromMaterial(isTrans && templateTrans != null ? templateTrans : templateOpaque);
                mat.shader = targetShader;
                mat.name = entry.name;

                // Clear template's Milltina-specific textures before applying Lunabelle's textures
                string[] clearTexProps =
                {
                    "_MainTex", "_BaseMap", "_BaseColorMap", "_BumpMap", "_Bump2ndMap",
                    "_Main2ndTex", "_Main2ndBlendMask", "_Main3rdTex", "_Main3rdBlendMask",
                    "_MainColorAdjustMask", "_AlphaMask", "_ShadowBorderMask", "_ShadowStrengthMask",
                    "_MatCapTex", "_MatCapBlendMask", "_MatCap2ndTex", "_MatCap2ndBlendMask",
                    "_RimColorTex", "_RimShadeMask", "_ReflectionColorTex", "_SmoothnessTex",
                    "_OutlineTex", "_OutlineWidthMask"
                };
                for (int ci = 0; ci < clearTexProps.Length; ci++)
                    if (mat.HasProperty(clearTexProps[ci])) mat.SetTexture(clearTexProps[ci], null);

                if (isGlass)
                {
                    // Clean translucent URP glass lens using lilSSRT Transparent + Oyasumisan horizon gradation matcap
                    if (mat.HasProperty("_Color")) mat.SetColor("_Color", new Color(0.86f, 0.91f, 0.97f, 0.22f));
                    if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
                    if (mat.HasProperty("_AlphaMaskMode")) mat.SetFloat("_AlphaMaskMode", 0f);
                    if (mat.HasProperty("_UseShadow")) mat.SetFloat("_UseShadow", 0f);
                    if (mat.HasProperty("_UseBumpMap")) mat.SetFloat("_UseBumpMap", 0f);
                    if (mat.HasProperty("_UseMain2ndTex")) mat.SetFloat("_UseMain2ndTex", 0f);
                    if (mat.HasProperty("_UseMain3rdTex")) mat.SetFloat("_UseMain3rdTex", 0f);
                    if (mat.HasProperty("_UseMatCap")) mat.SetFloat("_UseMatCap", 1f);
                    if (mat.HasProperty("_MatCapBlendMode")) mat.SetFloat("_MatCapBlendMode", 1f);
                    if (mat.HasProperty("_MatCapBlend")) mat.SetFloat("_MatCapBlend", 0.55f);
                    if (mat.HasProperty("_MatCapColor")) mat.SetColor("_MatCapColor", new Color(0.95f, 0.98f, 1.0f, 0.55f));
                    if (mat.HasProperty("_UseRim")) mat.SetFloat("_UseRim", 1f);
                    if (mat.HasProperty("_RimColor")) mat.SetColor("_RimColor", new Color(1f, 1f, 1f, 0.55f));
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
                else
                {
                    // Transfer exact authored lilToon floats, colors, and textures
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
                            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(ts.assetPath);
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

                    // Keep subtle cohesive Milltina outline width and double-sided rendering on cloth/lace
                    if (mat.HasProperty("_OutlineWidth"))
                        mat.SetFloat("_OutlineWidth", Mathf.Min(mat.GetFloat("_OutlineWidth"), 0.045f));
                }

                // Apply unified Milltina lilSSRT lighting spec (RTAO ON for Opaque, OFF for Transparent for RTX 50 safety)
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

        private static Material ResolveLunabelleSlotMaterial(
            string srcMeshName,
            string slotMatName,
            Dictionary<string, Material> matsByName)
        {
            string key;
            if (slotMatName.IndexOf("UV1", StringComparison.OrdinalIgnoreCase) >= 0) key = "Lunabelle_UV1_BW";
            else if (slotMatName.IndexOf("UV2", StringComparison.OrdinalIgnoreCase) >= 0) key = "Lunabelle_UV2_BW";
            else if (slotMatName.IndexOf("UV3", StringComparison.OrdinalIgnoreCase) >= 0) key = "Lunabelle_UV3_BW";
            else if (slotMatName.IndexOf("UV4", StringComparison.OrdinalIgnoreCase) >= 0) key = "Lunabelle_UV4_BW";
            else if (slotMatName.IndexOf("UV5", StringComparison.OrdinalIgnoreCase) >= 0) key = "Lunabelle_UV5_BW";
            else if (slotMatName.IndexOf("UV6", StringComparison.OrdinalIgnoreCase) >= 0)
                key = string.Equals(srcMeshName, "E#2_Heel", StringComparison.OrdinalIgnoreCase)
                    ? "Lunabelle_UV6_Heel_BW"
                    : "Lunabelle_UV6_Stocking_White2";
            else if (slotMatName.IndexOf("UV7", StringComparison.OrdinalIgnoreCase) >= 0) key = "Lunabelle_UV7_CatEarTail_BW";
            else if (slotMatName.IndexOf("NameCard", StringComparison.OrdinalIgnoreCase) >= 0) key = "Lunabelle_NameCard_BW";
            else if (slotMatName.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0) key = "Lunabelle_Glasses_Lens";
            else if (slotMatName.IndexOf("Metal", StringComparison.OrdinalIgnoreCase) >= 0) key = "Lunabelle_Metal_Gold";
            else throw new InvalidOperationException($"Unmapped Lunabelle material slot '{slotMatName}' on mesh '{srcMeshName}'.");

            if (!matsByName.TryGetValue(key, out Material m) || m == null)
                throw new InvalidOperationException($"Missing built Lunabelle material '{key}' for '{srcMeshName}'.");
            return m;
        }

        private struct LunabelleColliderSet
        {
            public VRMSpringBoneColliderGroup[] headOnly;
            public VRMSpringBoneColliderGroup[] torsoAndHips;
            public VRMSpringBoneColliderGroup[] hipsAndLegs;
        }

        private static LunabelleColliderSet EnsureLunabelleBodyColliders(Dictionary<string, Transform> millBoneMapCI)
        {
            var headList = new List<VRMSpringBoneColliderGroup>(2);
            var torsoList = new List<VRMSpringBoneColliderGroup>(6);
            var legsList = new List<VRMSpringBoneColliderGroup>(6);

            if (millBoneMapCI.TryGetValue("Head", out Transform headB) && headB != null)
            {
                var cg = headB.Find("HairCollider_Head")?.GetComponent<VRMSpringBoneColliderGroup>();
                if (cg != null) headList.Add(cg);
            }
            if (millBoneMapCI.TryGetValue("Chest", out Transform chestB) && chestB != null)
            {
                var cg = chestB.Find("HairCollider_Chest")?.GetComponent<VRMSpringBoneColliderGroup>();
                if (cg != null) torsoList.Add(cg);
            }
            if (millBoneMapCI.TryGetValue("Spine", out Transform spineB) && spineB != null)
            {
                var cg = spineB.Find("HairCollider_Spine")?.GetComponent<VRMSpringBoneColliderGroup>();
                if (cg != null) torsoList.Add(cg);
            }
            if (millBoneMapCI.TryGetValue("Hips", out Transform hipsB) && hipsB != null)
            {
                var hipsCg = EnsureChildHairColliderGroup(hipsB, "OutfitCollider_Hips", new[]
                {
                    new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, 0.01f, -0.01f), Radius = 0.105f },
                    new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(-0.045f, -0.025f, -0.02f), Radius = 0.088f },
                    new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3( 0.045f, -0.025f, -0.02f), Radius = 0.088f }
                });
                torsoList.Add(hipsCg);
                legsList.Add(hipsCg);
            }
            if (millBoneMapCI.TryGetValue("Upper_leg_L", out Transform legL) && legL != null)
            {
                var cgL = EnsureChildHairColliderGroup(legL, "OutfitCollider_UpperLeg_L", new[]
                {
                    new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, -0.08f, 0f), Radius = 0.078f },
                    new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, -0.20f, 0f), Radius = 0.068f },
                    new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, -0.32f, 0f), Radius = 0.056f }
                });
                legsList.Add(cgL);
                torsoList.Add(cgL);
            }
            if (millBoneMapCI.TryGetValue("Upper_leg_R", out Transform legR) && legR != null)
            {
                var cgR = EnsureChildHairColliderGroup(legR, "OutfitCollider_UpperLeg_R", new[]
                {
                    new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, -0.08f, 0f), Radius = 0.078f },
                    new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, -0.20f, 0f), Radius = 0.068f },
                    new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, -0.32f, 0f), Radius = 0.056f }
                });
                legsList.Add(cgR);
                torsoList.Add(cgR);
            }

            return new LunabelleColliderSet
            {
                headOnly = headList.ToArray(),
                torsoAndHips = torsoList.ToArray(),
                hipsAndLegs = legsList.ToArray()
            };
        }

        private static int BuildLunabelleSpringBones(
            Transform secondaryRoot,
            Dictionary<string, Transform> dstE2ByName,
            LunabelleColliderSet colliders)
        {
            int count = 0;

            // 1) Persistent Cat Traits container (always active GameObject; individual CatTraits_Ear / CatTraits_Tail enabled per chip)
            var catGo = new GameObject(CatTraitsSpringContainerName);
            catGo.transform.SetParent(secondaryRoot, worldPositionStays: false);
            catGo.SetActive(true);

            count += AddOutfitSpringBone(catGo, "CatTraits_Ear", dstE2ByName,
                new[] { "E#2_Neko_Ear_Root_L", "E#2_Neko_Ear_Root_R" },
                stiffness: 1.55f, drag: 0.45f, gravity: 0.02f, hitRadius: 0.010f,
                colliders.headOnly, startEnabled: false);

            count += AddOutfitSpringBone(catGo, "CatTraits_Tail", dstE2ByName,
                new[] { "E#2_Neko_Tail_Root" },
                stiffness: 0.85f, drag: 0.48f, gravity: 0.08f, hitRadius: 0.018f,
                colliders.torsoAndHips, startEnabled: false);

            // 2) Lunabelle Outfit container (inactive by default until Outfit Preset 1 is selected)
            var outfitGo = new GameObject(LunabelleSpringContainerName);
            outfitGo.transform.SetParent(secondaryRoot, worldPositionStays: false);

            count += AddOutfitSpringBone(outfitGo, "Lunabelle_Skirt", dstE2ByName,
                new[]
                {
                    "E#2_Skirt_Front_Root", "E#2_Skirt_Back_Root",
                    "E#2_Skirt_A_Root_L", "E#2_Skirt_A_Root_R",
                    "E#2_Skirt_B_Root_L", "E#2_Skirt_B_Root_R",
                    "E#2_Skirt_C_Root_L", "E#2_Skirt_C_Root_R",
                    "E#2_Skirt_D_Root_L", "E#2_Skirt_D_Root_R",
                    "E#2_Skirt_E_Root_L", "E#2_Skirt_E_Root_R",
                    "E#2_Skirt_F_Root_L", "E#2_Skirt_F_Root_R",
                    "E#2_Skirt_G_Root_L", "E#2_Skirt_G_Root_R",
                    "E#2_Skirt_H_Root_L", "E#2_Skirt_H_Root_R",
                    "E#2_Skirt_I_Root_L", "E#2_Skirt_I_Root_R",
                    "E#2_Skirt_J_Root_L", "E#2_Skirt_J_Root_R",
                    "E#2_Skirt_K_Root_L", "E#2_Skirt_K_Root_R",
                    "E#2_Skirt_L_Root_L", "E#2_Skirt_L_Root_R"
                },
                stiffness: 1.05f, drag: 0.52f, gravity: 0.18f, hitRadius: 0.022f,
                colliders.hipsAndLegs, startEnabled: true);

            count += AddOutfitSpringBone(outfitGo, "Lunabelle_WaistRibbon", dstE2ByName,
                new[] { "E#2_Waist_Ribbon_A_Root_L", "E#2_Waist_Ribbon_A_Root_R", "E#2_Waist_Ribbon_B_Root_L", "E#2_Waist_Ribbon_B_Root_R" },
                stiffness: 1.15f, drag: 0.50f, gravity: 0.14f, hitRadius: 0.014f,
                colliders.hipsAndLegs, startEnabled: true);

            count += AddOutfitSpringBone(outfitGo, "Lunabelle_NeckCollar", dstE2ByName,
                new[] { "E#2_Neck_Collar_Root_L", "E#2_Neck_Collar_Root_R", "E#2_Neck_Collar_Bell_Root" },
                stiffness: 1.45f, drag: 0.52f, gravity: 0.08f, hitRadius: 0.006f,
                colliders.torsoAndHips, startEnabled: true);

            count += AddOutfitSpringBone(outfitGo, "Lunabelle_HeadRibbon", dstE2ByName,
                new[] { "E#2_Head_Ribbon_Root_L", "E#2_Head_Ribbon_Root_R", "E#2_HairPin_Ribbon_Root_L", "E#2_HairPin_Ribbon_Root_R" },
                stiffness: 1.30f, drag: 0.48f, gravity: 0.10f, hitRadius: 0.008f,
                colliders.headOnly, startEnabled: true);

            count += AddOutfitSpringBone(outfitGo, "Lunabelle_SmallRibbons", dstE2ByName,
                new[]
                {
                    "E#2_Bolero_Ribbon_Root_L", "E#2_Bolero_Ribbon_Root_R",
                    "E#2_Garter_Ribbon_Root_L", "E#2_Garter_Ribbon_Root_R",
                    "E#2_Maid_Top_Ribbon_Root.L", "E#2_Maid_Top_Ribbon_Root.R"
                },
                stiffness: 1.40f, drag: 0.54f, gravity: 0.08f, hitRadius: 0.005f,
                Array.Empty<VRMSpringBoneColliderGroup>(), startEnabled: true);

            outfitGo.SetActive(false);
            return count;
        }

        private static int AddOutfitSpringBone(
            GameObject container,
            string comment,
            Dictionary<string, Transform> dstE2ByName,
            string[] rootNames,
            float stiffness,
            float drag,
            float gravity,
            float hitRadius,
            VRMSpringBoneColliderGroup[] candidateColliders,
            bool startEnabled)
        {
            var roots = new List<Transform>(rootNames.Length);
            for (int i = 0; i < rootNames.Length; i++)
            {
                if (dstE2ByName.TryGetValue(rootNames[i], out Transform t) && t != null)
                    roots.Add(t);
            }
            if (roots.Count == 0) return 0;

            var sb = container.AddComponent<VRMSpringBone>();
            sb.m_comment = comment;
            sb.m_stiffnessForce = stiffness;
            sb.m_dragForce = drag;
            sb.m_gravityPower = gravity;
            sb.m_gravityDir = Vector3.down;
            sb.m_hitRadius = hitRadius;
            sb.RootBones = roots;
            sb.ColliderGroups = (candidateColliders != null && candidateColliders.Length > 0)
                ? FilterRestNonOverlappingColliders(roots, hitRadius, candidateColliders, comment)
                : Array.Empty<VRMSpringBoneColliderGroup>();
            sb.enabled = startEnabled;
            return 1;
        }

        #endregion

        #region Runtime 3-Variant Diagnostic & High-Res Preview Sheet Capture

        /// <summary>
        /// Quantitatively verifies Lunabelle outfit preset switching, Cat Ear / Cat Tail <-> Default Ear / Tail
        /// exclusive switching, material/shader integrity, SpringBone gating, and Unity-runtime 3-variant
        /// (Cow0 / Cow100 / PlusXL) skinned mesh bounds & penetration against Milltina_body.
        /// </summary>
        public static void DiagnoseLunabelleThreeVariantsBatch()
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

                // 1) Verify Default boot state (Preset 0 active, Lunabelle meshes OFF, Cow Ears & Cow Tail ON)
                bool bootDefaultOk =
                    app.ActiveOutfitPresetIndex == 0 &&
                    app.PopulatedOutfitPresetCount >= 2 &&
                    app.IsOutfitPartEnabledById("ear_cow") &&
                    !app.IsOutfitPartEnabledById("ear_cat") &&
                    app.IsOutfitPartEnabledById("cowtail") &&
                    !app.IsOutfitPartEnabledById("cattail");

                // 2) Verify outfit-scoped Cat Ear / Cat Tail & Bunny Ear / Bunny Tail are NOT available on Default outfit (Preset 0)
                var catEarGo = charGo.transform.Find("Lunabelle_Neko_Ear")?.gameObject;
                var catTailGo = charGo.transform.Find("Lunabelle_Neko_Tail")?.gameObject;
                var cowEarGo = charGo.transform.Find("Milltina_cow_ears")?.gameObject;
                var cowTailGo = charGo.transform.Find("Milltina_cow_tail")?.gameObject;
                bool catBlockedOnDefaultOk =
                    !app.IsOutfitPartAvailableById("ear_cat") &&
                    !app.IsOutfitPartAvailableById("cattail") &&
                    !app.IsOutfitPartAvailableById("bunny_ear") &&
                    !app.IsOutfitPartAvailableById("bunny_tail") &&
                    !app.ToggleOutfitPartById("ear_cat") &&
                    !app.ToggleOutfitPartById("cattail") &&
                    (catEarGo == null || !catEarGo.activeSelf) &&
                    (catTailGo == null || !catTailGo.activeSelf);

                // 3) Switch to Outfit Preset 1 (ルナベル) — Cat Ear & Cat Tail become available ONLY here!
                app.SelectOutfitPreset(1);
                bool lunabelleSwitchOk =
                    app.ActiveOutfitPresetIndex == 1 &&
                    app.IsOutfitPartAvailableById("ear_cat") &&
                    app.IsOutfitPartAvailableById("cattail") &&
                    !app.IsOutfitPartAvailableById("bunny_ear") &&
                    !app.IsOutfitPartAvailableById("bunny_tail") &&
                    app.IsOutfitPartEnabledById("ear_cow") &&
                    app.IsOutfitPartEnabledById("cowtail") &&
                    app.IsOutfitPartEnabledById("bolero") &&
                    app.IsOutfitPartEnabledById("tops") &&
                    app.IsOutfitPartEnabledById("apron") &&
                    app.IsOutfitPartEnabledById("skirt");

                // Enable Cat Ears & Cat Tail on Lunabelle, verify mutual exclusivity with Cow Ears & Cow Tail
                app.ToggleOutfitPartById("ear_cat");
                app.ToggleOutfitPartById("cattail");
                bool catOnLunabelleOk =
                    app.IsOutfitPartEnabledById("ear_cat") &&
                    !app.IsOutfitPartEnabledById("ear_cow") &&
                    !app.IsOutfitPartEnabledById("ear_human") &&
                    app.IsOutfitPartEnabledById("cattail") &&
                    !app.IsOutfitPartEnabledById("cowtail") &&
                    catEarGo != null && catEarGo.activeSelf &&
                    catTailGo != null && catTailGo.activeSelf &&
                    (cowEarGo == null || !cowEarGo.activeSelf) &&
                    (cowTailGo == null || !cowTailGo.activeSelf);

                // Verify switching back to Cow Ears & Cow Tail while wearing Lunabelle
                app.ToggleOutfitPartById("ear_cow");
                app.ToggleOutfitPartById("cowtail");
                bool cowOnLunabelleOk =
                    app.IsOutfitPartEnabledById("ear_cow") &&
                    !app.IsOutfitPartEnabledById("ear_cat") &&
                    app.IsOutfitPartEnabledById("cowtail") &&
                    !app.IsOutfitPartEnabledById("cattail") &&
                    (catEarGo == null || !catEarGo.activeSelf) &&
                    (catTailGo == null || !catTailGo.activeSelf);

                // Re-enable Cat Ears + Cat Tail on Lunabelle for 3-variant geometry & material audit
                app.ToggleOutfitPartById("ear_cat");
                app.ToggleOutfitPartById("cattail");

                // Material/Shader completeness check across all active Lunabelle + Cat meshes
                int activeLunabelleRenderers = 0;
                int matsChecked = 0;
                int matsWithTex = 0;
                int errShaders = 0;
                var lunabelleSmrs = new List<SkinnedMeshRenderer>(24);
                SkinnedMeshRenderer bodySmr = null;
                foreach (var smr in charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == null) continue;
                    if (string.Equals(smr.gameObject.name, "Milltina_body", StringComparison.OrdinalIgnoreCase))
                        bodySmr = smr;
                    if (smr.gameObject.name.StartsWith("Lunabelle_", StringComparison.OrdinalIgnoreCase))
                    {
                        lunabelleSmrs.Add(smr);
                        if (smr.gameObject.activeInHierarchy)
                        {
                            activeLunabelleRenderers++;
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
                    }
                }

                // 4) Quantitative 3-variant Unity-runtime fit verification on a clean upright Milltina_Base instance
                //    (Animator disabled so we measure pure standing T-pose without Kneel/Lap motion displacement!)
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
                    app.SelectOutfitPreset(1);
                    if (!app.IsOutfitPartEnabledById("ear_cat")) app.ToggleOutfitPartById("ear_cat");
                    if (!app.IsOutfitPartEnabledById("cattail")) app.ToggleOutfitPartById("cattail");

                    var stLunaSmrs = new List<SkinnedMeshRenderer>(24);
                    SkinnedMeshRenderer stBodySmr = null;
                    foreach (var s in standingInst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (s == null) continue;
                        if (string.Equals(s.gameObject.name, "Milltina_body", StringComparison.OrdinalIgnoreCase)) stBodySmr = s;
                        if (s.gameObject.name.StartsWith("Lunabelle_", StringComparison.OrdinalIgnoreCase)) stLunaSmrs.Add(s);
                    }

                    for (int vi = 0; vi < 3; vi++)
                    {
                        app.SelectBodyVariant(vi, allowBlackout: false);

                        int fitActiveCount = 0;
                        foreach (var lsmr in stLunaSmrs)
                        {
                            if (lsmr.sharedMesh == null) continue;
                            int idx = lsmr.sharedMesh.GetBlendShapeIndex(fitBsNames[vi]);
                            if (idx >= 0 && lsmr.GetBlendShapeWeight(idx) > 99f)
                                fitActiveCount++;
                        }

                        float bodyChestMaxZ = MeasureSmrChestFrontMaxZ(standingInst.transform, stBodySmr, 0.72f, 0.96f);
                        float maidTopMaxZ = MeasureSmrChestFrontMaxZ(standingInst.transform, FindSmr(stLunaSmrs, "Lunabelle_Maid_Top"), 0.72f, 0.96f);
                        float apronTopMaxZ = MeasureSmrChestFrontMaxZ(standingInst.transform, FindSmr(stLunaSmrs, "Lunabelle_Apron_Top"), 0.72f, 0.96f);
                        float boleroMaxZ = MeasureSmrChestFrontMaxZ(standingInst.transform, FindSmr(stLunaSmrs, "Lunabelle_Bolero"), 0.72f, 0.96f);
                        float nameCardMaxZ = MeasureSmrChestFrontMaxZ(standingInst.transform, FindSmr(stLunaSmrs, "Lunabelle_NameCard"), 0.72f, 0.98f);

                    float maidClearMm = (maidTopMaxZ - bodyChestMaxZ) * 1000f;
                    float clothInsideBodyMm = MeasureClothBreastPenetrationIntoBodyMm(standingInst.transform, stBodySmr, FindSmr(stLunaSmrs, "Lunabelle_Maid_Top"));
                    bool vOk = fitActiveCount >= 6 && bodyChestMaxZ > 0.10f && maidClearMm >= 1.5f && maidClearMm <= 14.0f && clothInsideBodyMm <= 2.5f;
                    if (vOk) totalFitChecksPassed++;

                    Debug.Log(
                        $"LUNABELLE_FIT_DIAG: variant={vNames[vi]} fitBsActive={fitActiveCount} " +
                        $"bodyMaxZ={bodyChestMaxZ:F4} maidTopMaxZ={maidTopMaxZ:F4} (clear={maidClearMm:+0.00;-0.00}mm, clothMaxPen={clothInsideBodyMm:F2}mm) " +
                        $"apronMaxZ={apronTopMaxZ:F4} boleroMaxZ={boleroMaxZ:F4} nameCardMaxZ={nameCardMaxZ:F4} ok={vOk}");

                    variantSummaries.Add(
                        $"{{\"variant\":\"{vNames[vi]}\",\"fitBsActive\":{fitActiveCount}," +
                        $"\"bodyMaxZ\":{bodyChestMaxZ.ToString("F4", CultureInfo.InvariantCulture)}," +
                        $"\"maidTopMaxZ\":{maidTopMaxZ.ToString("F4", CultureInfo.InvariantCulture)}," +
                        $"\"maidClearMm\":{maidClearMm.ToString("F2", CultureInfo.InvariantCulture)}," +
                        $"\"clothMaxPenMm\":{clothInsideBodyMm.ToString("F2", CultureInfo.InvariantCulture)},\"ok\":{(vOk ? "true" : "false")}}}");
                    }

                    // Verify switching back to Preset 0 cleanly hides ALL 21 Lunabelle meshes (including Cat Ear/Tail!)
                    app.SelectOutfitPreset(0);
                    int leakedTmp = 0;
                    foreach (var lsmr in stLunaSmrs)
                    {
                        if (lsmr.gameObject.activeSelf) leakedTmp++;
                    }
                    if (leakedTmp > 0)
                        Debug.LogError($"LUNABELLE_LEAK_ERROR: {leakedTmp} Lunabelle meshes stayed active on Preset 0.");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(standingInst);
                }

                // Re-bind original scene character, enable Cat Ear/Tail on Lunabelle, then switch to Preset 0 & Preset 3:
                // verify 0 leaked Lunabelle meshes (INCLUDING Cat Ear/Tail!), Cat Ear/Tail unavailable on non-Lunabelle,
                // and default Cow Ear + Cow Tail cleanly auto-restored!
                app.BindCharacter(charGo);
                app.SelectOutfitPreset(1);
                app.ToggleOutfitPartById("ear_cat");
                app.ToggleOutfitPartById("cattail");
                app.SelectOutfitPreset(3);
                bool nonLunaScopedOk =
                    !app.IsOutfitPartAvailableById("ear_cat") &&
                    !app.IsOutfitPartAvailableById("cattail") &&
                    !app.IsOutfitPartAvailableById("bunny_ear") &&
                    !app.IsOutfitPartAvailableById("bunny_tail") &&
                    app.IsOutfitPartEnabledById("ear_cow") &&
                    app.IsOutfitPartEnabledById("cowtail") &&
                    (catEarGo == null || !catEarGo.activeSelf) &&
                    (catTailGo == null || !catTailGo.activeSelf);

                app.SelectOutfitPreset(0);
                int leakedLunabelleMeshes = 0;
                foreach (var lsmr in lunabelleSmrs)
                {
                    if (lsmr.gameObject.activeSelf) leakedLunabelleMeshes++;
                }
                bool defaultTraitsRestoredOk =
                    nonLunaScopedOk &&
                    app.IsOutfitPartEnabledById("ear_cow") &&
                    app.IsOutfitPartEnabledById("cowtail") &&
                    !app.IsOutfitPartAvailableById("ear_cat") &&
                    !app.IsOutfitPartAvailableById("cattail") &&
                    (cowEarGo == null || cowEarGo.activeSelf) &&
                    (cowTailGo == null || cowTailGo.activeSelf);

                bool allOk = bootDefaultOk && catBlockedOnDefaultOk && catOnLunabelleOk &&
                             lunabelleSwitchOk && cowOnLunabelleOk && defaultTraitsRestoredOk &&
                             errShaders == 0 && matsWithTex == matsChecked &&
                             totalFitChecksPassed == 3 && leakedLunabelleMeshes == 0;

                Debug.Log(
                    $"LUNABELLE_TRAIT_DIAG: bootDefaultOk={bootDefaultOk} catBlockedOnDefaultOk={catBlockedOnDefaultOk} " +
                    $"catOnLunabelleOk={catOnLunabelleOk} lunabelleSwitchOk={lunabelleSwitchOk} " +
                    $"cowOnLunabelleOk={cowOnLunabelleOk} defaultTraitsRestoredOk={defaultTraitsRestoredOk} " +
                    $"leakedLunabelleMeshes={leakedLunabelleMeshes} " +
                    $"activeRenderers={activeLunabelleRenderers} matsWithTex={matsWithTex}/{matsChecked} errShaders={errShaders}");

                Debug.Log(
                    "RESULT_JSON:{" +
                    $"\"ok\":{(allOk ? "true" : "false")}," +
                    $"\"bootDefaultOk\":{(bootDefaultOk ? "true" : "false")}," +
                    $"\"catSwitchOk\":{(catBlockedOnDefaultOk && catOnLunabelleOk && cowOnLunabelleOk && defaultTraitsRestoredOk ? "true" : "false")}," +
                    $"\"lunabelleSwitchOk\":{(lunabelleSwitchOk ? "true" : "false")}," +
                    $"\"leakedLunabelleMeshes\":{leakedLunabelleMeshes}," +
                    $"\"matsWithTex\":{matsWithTex},\"matsTotal\":{matsChecked},\"errShaders\":{errShaders}," +
                    $"\"fitChecksPassed\":{totalFitChecksPassed},\"variants\":[{string.Join(",", variantSummaries)}]" +
                    "}");

                EditorApplication.Exit(allOk ? 0 : 1);
            }
            catch (Exception ex)
            {
                Debug.LogError($"LUNABELLE_DIAG_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static SkinnedMeshRenderer FindSmr(List<SkinnedMeshRenderer> list, string name)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && string.Equals(list[i].gameObject.name, name, StringComparison.OrdinalIgnoreCase))
                    return list[i];
            return null;
        }

        private static float MeasureSmrChestFrontMaxZ(Transform charRoot, SkinnedMeshRenderer smr, float minY, float maxY)
        {
            if (smr == null) return -999f;
            bool origRecalc = smr.forceMatrixRecalculationPerRender;
            bool origOff = smr.updateWhenOffscreen;
            smr.forceMatrixRecalculationPerRender = true;
            smr.updateWhenOffscreen = true;
            var baked = new Mesh();
            try
            {
                smr.BakeMesh(baked, useScale: true);
                Matrix4x4 toW = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                Vector3[] verts = baked.vertices;
                float maxZ = -999f;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 wp = toW.MultiplyPoint3x4(verts[i]);
                    Vector3 lp = charRoot != null ? charRoot.InverseTransformPoint(wp) : wp;
                    if (lp.y >= minY && lp.y <= maxY && Mathf.Abs(lp.x) <= 0.16f && lp.z > maxZ)
                        maxZ = lp.z;
                }
                return maxZ;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(baked);
                smr.forceMatrixRecalculationPerRender = origRecalc;
                smr.updateWhenOffscreen = origOff;
            }
        }

        private static float MeasureClothBreastPenetrationIntoBodyMm(Transform charRoot, SkinnedMeshRenderer bodySmr, SkinnedMeshRenderer clothSmr)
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

                // Transform body vertices once to character-local space & gather front-breast triangles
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
                        if (Mathf.Abs(cent.x) > 0.17f || cent.y < 0.70f || cent.y > 0.98f || cent.z < 0.03f)
                            continue;
                        Vector3 n = Vector3.Cross(b - a, c - a);
                        float len = n.magnitude;
                        if (len > 1e-8f)
                            tris.Add((a, b, c, n / len, cent));
                    }
                }
                if (tris.Count == 0) return 999f;

                // Evaluate exact triangle-surface signed distance for every cloth vertex over the front breast dome
                float maxPenMm = 0f;
                Vector3[] cv = clothMesh.vertices;
                for (int i = 0; i < cv.Length; i++)
                {
                    Vector3 cp = charRoot.InverseTransformPoint(cToW.MultiplyPoint3x4(cv[i]));
                    if (Mathf.Abs(cp.x) > 0.15f || cp.y < 0.74f || cp.y > 0.94f || cp.z < 0.07f)
                        continue;

                    float bestD2 = 0.025f * 0.025f;
                    float bestSd = 1f;
                    for (int ti = 0; ti < tris.Count; ti++)
                    {
                        var tr = tris[ti];
                        if ((cp - tr.cent).sqrMagnitude > 0.038f * 0.038f) continue;
                        Vector3 q = ClosestPointOnTriangle(cp, tr.a, tr.b, tr.c);
                        float d2 = (cp - q).sqrMagnitude;
                        if (d2 < bestD2)
                        {
                            bestD2 = d2;
                            bestSd = Vector3.Dot(cp - q, tr.n);
                        }
                    }
                    if (bestSd < 0f)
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

        private static Vector3 ClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + (d1 / (d1 - d3)) * ab;
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + (d2 / (d2 - d6)) * ac;
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f) return b + ((d4 - d3) / ((d4 - d3) + (d5 - d6))) * (c - b);
            float denom = 1f / (va + vb + vc);
            return a + ab * (vb * denom) + ac * (vc * denom);
        }

        /// <summary>
        /// Renders two high-resolution PNG preview sheets (-Graphics REQUIRED):
        ///   Sheet 1 (3x2 grid): All 3 body variants (Cow0 / Cow100 / PlusXL) wearing Lunabelle + Cat Ears & Tail
        ///                       Top row = Full body front-3/4, Bottom row = Bust & Cat-Ear closeup!
        ///   Sheet 2 (3x1 grid): Left = PlusXL Back view (Cat Tail & Waist Ribbon),
        ///                       Center = Lunabelle + Default Cow Ears/Horns/Tail,
        ///                       Right = Default Outfit + Cat Ears & Cat Tail!
        /// </summary>
        public static void CaptureLunabelleThreeVariantsPreviewBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            string outSheet1 = GetArg("-outputSheet1", "../work_unity/previews/lunabelle_3variants_front_v01.png");
            string outSheet2 = GetArg("-outputSheet2", "../work_unity/previews/lunabelle_traits_and_back_v01.png");
            string outSheet3 = GetArg("-outputSheet3", "../work_unity/previews/lunabelle_cleavage_closeup_v02.png");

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
                Directory.CreateDirectory(Path.GetDirectoryName(fullOut3));
                Directory.CreateDirectory(Path.GetDirectoryName(fullOut1) ?? ".");
                Directory.CreateDirectory(Path.GetDirectoryName(fullOut2) ?? ".");

                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                if (menuCtrl == null)
                    throw new InvalidOperationException("SettingsMenuController missing.");

                var app = menuCtrl.CharacterAppearance ?? menuCtrl.GetComponent<CharacterAppearanceController>();
                menuCtrl.InitializeState();

                // Hide ALL scene root GameObjects so bedroom furniture/walls & kneeling scene character never interfere!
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

                // Spawn a clean upright standing Milltina_Base prefab at studio origin (Animator disabled -> pure standing rest pose!)
                GameObject basePrefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/Milltina/Milltina_Base.prefab");
                if (basePrefabAsset == null)
                    throw new FileNotFoundException("Missing Assets/GameCharacters/Milltina/Milltina_Base.prefab");

                charGo = UnityEngine.Object.Instantiate(basePrefabAsset);
                charGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                charGo.transform.localScale = Vector3.one;

                Animator anim = charGo.GetComponentInChildren<Animator>(true);
                if (anim != null) anim.enabled = false;
                var softBody = charGo.GetComponent<SoftBodyBreastController>();
                var neckLen = charGo.GetComponent<NeckLengthController>();

                app.BindCharacter(charGo);

                // Cache exact upright rest rotations for upper arms so we can re-apply clean 56 deg A-pose deterministically
                Transform uArmL = anim != null ? anim.GetBoneTransform(HumanBodyBones.LeftUpperArm) : null;
                Transform uArmR = anim != null ? anim.GetBoneTransform(HumanBodyBones.RightUpperArm) : null;
                Transform lArmL = anim != null ? anim.GetBoneTransform(HumanBodyBones.LeftLowerArm) : null;
                Transform lArmR = anim != null ? anim.GetBoneTransform(HumanBodyBones.RightLowerArm) : null;
                Quaternion restArmL = uArmL != null ? uArmL.localRotation : Quaternion.identity;
                Quaternion restArmR = uArmR != null ? uArmR.localRotation : Quaternion.identity;

                // Disable any remaining cameras & lights in scene
                foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (c != null) c.enabled = false;
                foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (l != null) l.enabled = false;

                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = new Color(0.62f, 0.60f, 0.58f, 1f);
                RenderSettings.ambientEquatorColor = new Color(0.46f, 0.44f, 0.44f, 1f);
                RenderSettings.ambientGroundColor = new Color(0.28f, 0.26f, 0.28f, 1f);

                // Ensure crisp studio lighting
                keyLightGo = new GameObject("LunabellePreviewKeyLight");
                var keyL = keyLightGo.AddComponent<Light>();
                keyL.type = LightType.Directional;
                keyL.intensity = 1.18f;
                keyL.color = new Color(1.00f, 0.97f, 0.94f, 1f);
                keyL.shadows = LightShadows.None;
                keyLightGo.transform.rotation = Quaternion.Euler(26f, 162f, 0f);

                fillLightGo = new GameObject("LunabellePreviewFillLight");
                var fillL = fillLightGo.AddComponent<Light>();
                fillL.type = LightType.Directional;
                fillL.intensity = 0.52f;
                fillL.color = new Color(0.88f, 0.92f, 1.00f, 1f);
                fillL.shadows = LightShadows.None;
                fillLightGo.transform.rotation = Quaternion.Euler(18f, -35f, 0f);

                camGo = new GameObject("LunabellePreviewCamera");
                Camera cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.16f, 0.19f, 1f);
                cam.fieldOfView = 30f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 20f;
                cam.allowHDR = false;
                cam.allowMSAA = true;

                // Force skinning recalculation on ALL SkinnedMeshRenderers
                var allSmrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int i = 0; i < allSmrs.Length; i++)
                {
                    if (allSmrs[i] == null) continue;
                    allSmrs[i].forceMatrixRecalculationPerRender = true;
                    allSmrs[i].updateWhenOffscreen = true;
                }

                // Pose helper: pure upright standing A-pose (arms gently lowered ~56 deg from T-pose!)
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

                    // Re-sync outfit fit BlendShapes & coupled body BlendShapes without resetting user traits
                    app.SyncFitAndCoupledBlendShapes();
                }

                // Progressive GPU warmup before real tile captures (RTX 50 safety)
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

                // =====================================================================
                // SHEET 1 (3x2): Cow0 / Cow100 / PlusXL wearing Lunabelle + Cat Ears/Tail
                //   Top Row    = Full Body (slightly angled 14 deg so chest volume pops!)
                //   Bottom Row = Bust & Cat-Ear Closeup
                // =====================================================================
                int tileW = 600, tileH = 740;
                int sheet1W = tileW * 3, sheet1H = tileH * 2;
                sheet1 = new Texture2D(sheet1W, sheet1H, TextureFormat.RGB24, false);
                var s1Lumas = new List<float>(6);

                app.SelectOutfitPreset(1);
                if (!app.IsOutfitPartEnabledById("ear_cat")) app.ToggleOutfitPartById("ear_cat");
                if (!app.IsOutfitPartEnabledById("cattail")) app.ToggleOutfitPartById("cattail");
                // Turn off cow horns so cat ears show cleanly
                if (app.IsOutfitPartEnabledById("horn_small")) app.ToggleOutfitPartById("horn_small");
                if (app.IsOutfitPartEnabledById("horn_big")) app.ToggleOutfitPartById("horn_big");

                PoseStandingAPose(0);
                WarmupRender(256, 256);

                for (int vi = 0; vi < 3; vi++)
                {
                    PoseStandingAPose(vi);
                    // Top row (y = tileH in bottom-left Unity Texture2D coords): Full body
                    Color32[] fullPx = RenderTile(
                        tileW, tileH,
                        camPos: new Vector3(0.46f, 0.78f, 3.15f),
                        lookAt: new Vector3(0.00f, 0.71f, 0.02f),
                        out float lumaFull);
                    s1Lumas.Add(lumaFull);
                    BlitTile(sheet1, fullPx, tileW, tileH, vi * tileW, tileH);

                    // Bottom row (y = 0): Upper-body & Bust/Cat-Ear closeup (slight 3/4 angle to verify 0mm clip!)
                    Color32[] closePx = RenderTile(
                        tileW, tileH,
                        camPos: new Vector3(0.46f, 0.96f, 1.12f),
                        lookAt: new Vector3(0.00f, 0.92f, 0.05f),
                        out float lumaClose);
                    s1Lumas.Add(lumaClose);
                    BlitTile(sheet1, closePx, tileW, tileH, vi * tileW, 0);
                }

                // Draw clean thin dark dividers & crisp header strip labels
                DrawGridDividers(sheet1, 3, 2, tileW, tileH);
                DrawHeaderBanner(sheet1, 0, tileH, tileW, tileH, "1: COW0 (LUNABELLE + CAT)");
                DrawHeaderBanner(sheet1, tileW, tileH, tileW, tileH, "2: COW100 (LUNABELLE + CAT)");
                DrawHeaderBanner(sheet1, tileW * 2, tileH, tileW, tileH, "3: PLUSXL (LUNABELLE + CAT)");
                DrawHeaderBanner(sheet1, 0, 0, tileW, tileH, "1: COW0 BUST CLOSEUP");
                DrawHeaderBanner(sheet1, tileW, 0, tileW, tileH, "2: COW100 BUST CLOSEUP");
                DrawHeaderBanner(sheet1, tileW * 2, 0, tileW, tileH, "3: PLUSXL BUST CLOSEUP");
                sheet1.Apply();
                File.WriteAllBytes(fullOut1, sheet1.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(sheet1);
                sheet1 = null;

                // =====================================================================
                // SHEET 3 (3x1): Tight Cleavage & Frill Macro Closeup for Cow0 / Cow100 / PlusXL
                // =====================================================================
                int s3W = tileW * 3, s3H = tileH;
                sheet3 = new Texture2D(s3W, s3H, TextureFormat.RGB24, false);
                var s3Lumas = new List<float>(3);
                Vector3[] macroCamPos =
                {
                    new Vector3(0.16f, 0.88f, 0.72f),
                    new Vector3(0.16f, 0.87f, 0.73f),
                    new Vector3(0.16f, 0.85f, 0.76f)
                };
                Vector3[] macroLookAt =
                {
                    new Vector3(0.00f, 0.84f, 0.12f),
                    new Vector3(0.00f, 0.83f, 0.13f),
                    new Vector3(0.00f, 0.80f, 0.15f)
                };
                for (int vi = 0; vi < 3; vi++)
                {
                    PoseStandingAPose(vi);
                    Color32[] macroPx = RenderTile(
                        tileW, tileH,
                        camPos: macroCamPos[vi],
                        lookAt: macroLookAt[vi],
                        out float lumaMacro);
                    s3Lumas.Add(lumaMacro);
                    BlitTile(sheet3, macroPx, tileW, tileH, vi * tileW, 0);
                }
                DrawGridDividers(sheet3, 3, 1, tileW, tileH);
                DrawHeaderBanner(sheet3, 0, 0, tileW, tileH, "1: COW0 CLEAVAGE & FRILL");
                DrawHeaderBanner(sheet3, tileW, 0, tileW, tileH, "2: COW100 CLEAVAGE & FRILL");
                DrawHeaderBanner(sheet3, tileW * 2, 0, tileW, tileH, "3: PLUSXL CLEAVAGE & FRILL");
                sheet3.Apply();
                File.WriteAllBytes(fullOut3, sheet3.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(sheet3);
                sheet3 = null;

                // =====================================================================
                // SHEET 2 (3x1):
                //   Tile 0: PlusXL Lunabelle + Cat Ears/Tail — BACK 3/4 VIEW (Cat Tail + Waist Ribbon!)
                //   Tile 1: Cow100 Lunabelle + Default Cow Ears / Horns / Cow Tail
                //   Tile 2: Cow100 Default Outfit + Lunabelle Cat Ears & Cat Tail
                // =====================================================================
                int s2W = tileW * 3, s2H = tileH;
                sheet2 = new Texture2D(s2W, s2H, TextureFormat.RGB24, false);
                var s2Lumas = new List<float>(3);

                // Tile 0: Back 3/4 view (PlusXL + Lunabelle + Cat Ears/Tail)
                PoseStandingAPose(2);
                Color32[] backPx = RenderTile(
                    tileW, tileH,
                    camPos: new Vector3(0.80f, 0.78f, -3.05f),
                    lookAt: new Vector3(0.00f, 0.71f, 0.00f),
                    out float lumaBack);
                s2Lumas.Add(lumaBack);
                BlitTile(sheet2, backPx, tileW, tileH, 0, 0);

                // Tile 1: Lunabelle + Default Cow Ears / Horn(Small) / Cow Tail
                app.ToggleOutfitPartById("ear_cow");
                if (!app.IsOutfitPartEnabledById("horn_small")) app.ToggleOutfitPartById("horn_small");
                app.ToggleOutfitPartById("cowtail");
                PoseStandingAPose(1);
                Color32[] cowOnLunaPx = RenderTile(
                    tileW, tileH,
                    camPos: new Vector3(0.44f, 0.80f, 3.12f),
                    lookAt: new Vector3(0.00f, 0.71f, 0.02f),
                    out float lumaCowOnLuna);
                s2Lumas.Add(lumaCowOnLuna);
                BlitTile(sheet2, cowOnLunaPx, tileW, tileH, tileW, 0);

                // Tile 2: Default Outfit + Lunabelle Cat Ears & Cat Tail (horns OFF)
                app.SelectOutfitPreset(0);
                app.ToggleOutfitPartById("ear_cat");
                if (app.IsOutfitPartEnabledById("horn_small")) app.ToggleOutfitPartById("horn_small");
                app.ToggleOutfitPartById("cattail");
                PoseStandingAPose(1);
                Color32[] catOnDefPx = RenderTile(
                    tileW, tileH,
                    camPos: new Vector3(0.50f, 0.78f, 3.12f),
                    lookAt: new Vector3(0.00f, 0.71f, 0.02f),
                    out float lumaCatOnDef);
                s2Lumas.Add(lumaCatOnDef);
                BlitTile(sheet2, catOnDefPx, tileW, tileH, tileW * 2, 0);

                DrawGridDividers(sheet2, 3, 1, tileW, tileH);
                DrawHeaderBanner(sheet2, 0, 0, tileW, tileH, "PLUSXL BACK (CAT TAIL)");
                DrawHeaderBanner(sheet2, tileW, 0, tileW, tileH, "LUNABELLE + COW EARS/TAIL");
                DrawHeaderBanner(sheet2, tileW * 2, 0, tileW, tileH, "DEFAULT + CAT EARS/TAIL");
                sheet2.Apply();
                File.WriteAllBytes(fullOut2, sheet2.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(sheet2);
                sheet2 = null;

                long bytes1 = new FileInfo(fullOut1).Length;
                long bytes2 = new FileInfo(fullOut2).Length;
                long bytes3 = new FileInfo(fullOut3).Length;
                float minLuma = 999f;
                foreach (float l in s1Lumas) if (l < minLuma) minLuma = l;
                foreach (float l in s2Lumas) if (l < minLuma) minLuma = l;
                foreach (float l in s3Lumas) if (l < minLuma) minLuma = l;
                bool ok = bytes1 > 50000 && bytes2 > 50000 && bytes3 > 50000 && minLuma > 25f;

                Debug.Log($"LUNABELLE_PREVIEW_DIAG: sheet1={bytes1}B ({sheet1W}x{sheet1H}) sheet2={bytes2}B ({s2W}x{s2H}) sheet3={bytes3}B ({s3W}x{s3H}) minTileLuma={minLuma:F1} ok={ok}");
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
                Debug.LogError($"LUNABELLE_PREVIEW_ERROR: {ex}");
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

        private static void BlitTile(Texture2D dst, Color32[] src, int w, int h, int dstX, int dstY)
        {
            dst.SetPixels32(dstX, dstY, w, h, src);
        }

        private static void DrawGridDividers(Texture2D tex, int cols, int rows, int tileW, int tileH)
        {
            Color32 line = new Color32(28, 28, 34, 255);
            int W = tex.width, H = tex.height;
            for (int c = 1; c < cols; c++)
            {
                int x0 = c * tileW - 2;
                for (int dx = 0; dx < 4; dx++)
                    for (int y = 0; y < H; y++)
                        if (x0 + dx >= 0 && x0 + dx < W) tex.SetPixel(x0 + dx, y, line);
            }
            for (int r = 1; r < rows; r++)
            {
                int y0 = r * tileH - 2;
                for (int dy = 0; dy < 4; dy++)
                    for (int x = 0; x < W; x++)
                        if (y0 + dy >= 0 && y0 + dy < H) tex.SetPixel(x, y0 + dy, line);
            }
        }

        private static void DrawHeaderBanner(Texture2D tex, int tileX, int tileY, int tileW, int tileH, string text)
        {
            const int barH = 34;
            int yTop = tileY + tileH;
            int yBot = yTop - barH;
            Color32 bg = new Color32(18, 20, 26, 255);
            Color32 fg = new Color32(246, 232, 178, 255);
            for (int y = yBot; y < yTop; y++)
                for (int x = tileX; x < tileX + tileW; x++)
                    tex.SetPixel(x, y, bg);

            const int scale = 2;
            int charAdvance = 6 * scale;
            int totalW = text.Length * charAdvance;
            int startX = tileX + Mathf.Max(8, (tileW - totalW) / 2);
            int startY = yBot + (barH - 7 * scale) / 2;

            for (int ci = 0; ci < text.Length; ci++)
            {
                byte[] rows = GetTinyGlyph5x7(char.ToUpperInvariant(text[ci]));
                int gx = startX + ci * charAdvance;
                for (int r = 0; r < 7; r++)
                {
                    byte bits = rows[r];
                    int py = startY + (6 - r) * scale;
                    for (int c = 0; c < 5; c++)
                    {
                        if ((bits & (1 << (4 - c))) == 0) continue;
                        int px = gx + c * scale;
                        for (int dy = 0; dy < scale; dy++)
                            for (int dx = 0; dx < scale; dx++)
                                if (px + dx >= tileX && px + dx < tileX + tileW && py + dy >= yBot && py + dy < yTop)
                                    tex.SetPixel(px + dx, py + dy, fg);
                    }
                }
            }
        }

        private static byte[] GetTinyGlyph5x7(char ch)
        {
            switch (ch)
            {
                case '0': return new byte[] { 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E };
                case '1': return new byte[] { 0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E };
                case '2': return new byte[] { 0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F };
                case '3': return new byte[] { 0x1E, 0x01, 0x01, 0x0E, 0x01, 0x01, 0x1E };
                case 'A': return new byte[] { 0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 };
                case 'B': return new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E };
                case 'C': return new byte[] { 0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E };
                case 'D': return new byte[] { 0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C };
                case 'E': return new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F };
                case 'F': return new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10 };
                case 'G': return new byte[] { 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0E };
                case 'H': return new byte[] { 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 };
                case 'I': return new byte[] { 0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E };
                case 'K': return new byte[] { 0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11 };
                case 'L': return new byte[] { 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F };
                case 'M': return new byte[] { 0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11 };
                case 'N': return new byte[] { 0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11 };
                case 'O': return new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E };
                case 'P': return new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10 };
                case 'R': return new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11 };
                case 'S': return new byte[] { 0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E };
                case 'T': return new byte[] { 0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04 };
                case 'U': return new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E };
                case 'V': return new byte[] { 0x11, 0x11, 0x11, 0x11, 0x0A, 0x0A, 0x04 };
                case 'W': return new byte[] { 0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11 };
                case 'X': return new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11 };
                case 'Y': return new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04 };
                case ':': return new byte[] { 0x00, 0x04, 0x04, 0x00, 0x04, 0x04, 0x00 };
                case '+': return new byte[] { 0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00 };
                case '/': return new byte[] { 0x01, 0x01, 0x02, 0x04, 0x08, 0x10, 0x10 };
                case '(': return new byte[] { 0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02 };
                case ')': return new byte[] { 0x08, 0x04, 0x02, 0x02, 0x02, 0x04, 0x08 };
                default:  return new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
            }
        }

        #endregion
    }
}
