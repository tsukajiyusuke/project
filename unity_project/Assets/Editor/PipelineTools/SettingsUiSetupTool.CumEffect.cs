#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRGame.SoftBody;
using VRGame.UI;
using VRProject.Playable;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        public const string CumRootFolder = "Assets/GameCharacters/Common/Cum";
        private const string CumPlayableScenePath = "Assets/Scenes/MilltinaPlayableScene.unity";
        public const string CumGeneratedFolder = "Assets/GameCharacters/Common/Cum/Generated";
        public const string CumMilkFbxPath = "Assets/GameCharacters/Common/Cum/GPZ_Milk.fbx";
        public const string CumMilkMatCapPath = "Assets/GameCharacters/Common/Cum/GPZ_Milk_MatCap.png";
        public const string CumMilkMaterialPath = "Assets/GameCharacters/Common/Cum/GPZ_Milk.mat";
        public const string CumAnimProfilePath = "Assets/GameCharacters/Common/Cum/GPZ_Cum_AnimProfile.asset";
        public const string CumExecClipPath = "Assets/GameCharacters/Common/Cum/Clips/GPZ_Cum_Exec.anim";
        public const string CumStayClipPath = "Assets/GameCharacters/Common/Cum/Clips/GPZ_Cum_Stay.anim";
        public const string CumClearClipPath = "Assets/GameCharacters/Common/Cum/Clips/GPZ_Cum_Clear.anim";
        public const string CumPartnerPrefabPath = "Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab";

        private static readonly Vector3 GpzMilkFromSocket = new Vector3(0f, -0.004f, 0f);
        private static readonly Vector3 GpzJetBaseFromRetract = new Vector3(0f, 0.0197f, -0.0035f);

        private static readonly (MilltinaNoBraBodyShape shape, string suffix, string prefabPath)[] CumVariantSpecs =
        {
            (MilltinaNoBraBodyShape.NoBra_Big100_Cow100, "Cow100", "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100.prefab"),
            (MilltinaNoBraBodyShape.NoBra_Big100_Cow0, "Cow0", "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow0.prefab"),
            (MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL, "PlusXL", "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100_PlusXL.prefab"),
        };

        /// <summary>
        /// Builds OpenXR-native GPZ_Cum visual assets (URP lilToonTransparent GPZ_Milk.mat,
        /// plug-tip-pivoted GPZ_Jet mesh, 3-variant breast-conformed &amp; 4-bone skinned GPZ_Pool_A/B meshes,
        /// exact GPZ_Cum_Exec/Stay/Clear animation curves), wires PlayableCumEffectController into
        /// MilltinaPlayableScene.unity, and runs full quantitative verification.
        /// Pass -diagnoseOnly true to run verification without modifying assets or scene.
        /// </summary>
        public static void WireAndVerifyCumEffectBatch()
        {
            bool diagnoseOnly = HasBatchArg("-diagnoseOnly", "true");
            try
            {
                GPZCumAnimationProfile profile;
                if (!diagnoseOnly)
                {
                    ConfigureCumImportSettings();
                    Material milkMat = BuildOrUpdateCumMilkMaterial();
                    Mesh jetMesh = BuildPivotedJetMesh();
                    var variantPools = BuildVariantConformedPoolMeshes();
                    var partnerSubNavelPool = BuildPartnerSubNavelPoolMeshes();
                    profile = BuildOrUpdateCumAnimProfile(milkMat, jetMesh, variantPools, partnerSubNavelPool);
                }
                else
                {
                    profile = AssetDatabase.LoadAssetAtPath<GPZCumAnimationProfile>(CumAnimProfilePath);
                    if (profile == null)
                        throw new FileNotFoundException("GPZ_Cum_AnimProfile not found (run without -diagnoseOnly first): " + CumAnimProfilePath);
                }

                // Open MilltinaPlayableScene and wire PlayableCumEffectController
                var scene = EditorSceneManager.OpenScene(CumPlayableScenePath, OpenSceneMode.Single);
                var voiceCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableVoiceAndCountdownController>(FindObjectsInactive.Include);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var appCtrl = UnityEngine.Object.FindFirstObjectByType<CharacterAppearanceController>(FindObjectsInactive.Include);
                if (voiceCtrl == null || menuCtrl == null || appCtrl == null)
                    throw new InvalidOperationException("Missing PlayableVoiceAndCountdownController, SettingsMenuController, or CharacterAppearanceController in MilltinaPlayableScene.");

                var cumCtrl = voiceCtrl.GetComponent<PlayableCumEffectController>()
                    ?? UnityEngine.Object.FindFirstObjectByType<PlayableCumEffectController>(FindObjectsInactive.Include);
                if (cumCtrl == null)
                {
                    if (diagnoseOnly)
                        throw new InvalidOperationException("PlayableCumEffectController missing in scene (run without -diagnoseOnly first).");
                    cumCtrl = voiceCtrl.gameObject.AddComponent<PlayableCumEffectController>();
                }

                if (!diagnoseOnly)
                {
                    profile = AssetDatabase.LoadAssetAtPath<GPZCumAnimationProfile>(CumAnimProfilePath);
                    cumCtrl.EditorBindReferences(profile, voiceCtrl, menuCtrl, appCtrl);
                    voiceCtrl.EditorBindCumEffectController(cumCtrl);
                    EditorUtility.SetDirty(cumCtrl);
                    EditorUtility.SetDirty(voiceCtrl);
                    EditorSceneManager.MarkSceneDirty(scene);
                    EditorSceneManager.SaveScene(scene);
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                    profile = AssetDatabase.LoadAssetAtPath<GPZCumAnimationProfile>(CumAnimProfilePath);
                    cumCtrl.EditorBindReferences(profile, voiceCtrl, menuCtrl, appCtrl);
                    Debug.Log($"CUM_EFFECT_WIRE: Wired PlayableCumEffectController + GPZ_Cum_AnimProfile into {CumPlayableScenePath}");
                }

                // Run full 7-part quantitative verification
                VerifyCumEffectInOpenScene(cumCtrl, voiceCtrl, menuCtrl, appCtrl, profile);
            }
            catch (Exception ex)
            {
                Debug.LogError("CUM_EFFECT_ERROR: " + ex);
                throw;
            }
        }

        private static bool HasBatchArg(string key, string expectedVal)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(args[i + 1], expectedVal, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static void EnsureAssetDirectory(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath))
                return;
            string parent = Path.GetDirectoryName(folderPath).Replace('\\', '/');
            string leaf = Path.GetFileName(folderPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
                EnsureAssetDirectory(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        private static void ConfigureCumImportSettings()
        {
            EnsureAssetDirectory(CumRootFolder);
            EnsureAssetDirectory(CumGeneratedFolder);

            var fbxImporter = AssetImporter.GetAtPath(CumMilkFbxPath) as ModelImporter;
            if (fbxImporter == null)
                throw new FileNotFoundException("GPZ_Milk.fbx not found at " + CumMilkFbxPath);

            bool dirty = false;
            if (!fbxImporter.isReadable) { fbxImporter.isReadable = true; dirty = true; }
            if (!fbxImporter.importBlendShapes) { fbxImporter.importBlendShapes = true; dirty = true; }
            if (fbxImporter.materialImportMode != ModelImporterMaterialImportMode.None)
            {
                fbxImporter.materialImportMode = ModelImporterMaterialImportMode.None;
                dirty = true;
            }
            if (dirty)
                fbxImporter.SaveAndReimport();

            var texImporter = AssetImporter.GetAtPath(CumMilkMatCapPath) as TextureImporter;
            if (texImporter == null)
                throw new FileNotFoundException("GPZ_Milk_MatCap.png not found at " + CumMilkMatCapPath);
            if (!texImporter.sRGBTexture || texImporter.wrapMode != TextureWrapMode.Clamp)
            {
                texImporter.sRGBTexture = true;
                texImporter.wrapMode = TextureWrapMode.Clamp;
                texImporter.SaveAndReimport();
            }
        }

        private static Material BuildOrUpdateCumMilkMaterial()
        {
            Shader sh = Shader.Find("VRGame/URP/CumMilk");
            if (sh == null || sh.name.Contains("Error"))
                throw new InvalidOperationException("VRGame/URP/CumMilk shader not found for GPZ_Milk.mat.");

            Texture2D matCap = AssetDatabase.LoadAssetAtPath<Texture2D>(CumMilkMatCapPath);
            if (matCap == null)
                throw new FileNotFoundException("GPZ_Milk_MatCap.png failed to load.");

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(CumMilkMaterialPath);
            if (mat == null)
            {
                mat = new Material(sh) { name = "GPZ_Milk" };
                AssetDatabase.CreateAsset(mat, CumMilkMaterialPath);
            }
            else
            {
                mat.shader = sh;
            }

            // Native URP VRGame/URP/CumMilk properties (OpenXR stereo safe, organic radial spread + live plug wrap)
            mat.SetColor("_Color", new Color(0.97f, 0.96f, 0.95f, 0.90f));
            mat.SetColor("_ShadowColor", new Color(0.86f, 0.80f, 0.84f, 1f));
            mat.SetTexture("_MatCapTex", matCap);
            mat.SetColor("_MatCapColor", new Color(0.98f, 0.92f, 0.90f, 1f));
            mat.SetFloat("_MatCapStrength", 0.72f);
            mat.SetColor("_RimColor", Color.white);
            mat.SetFloat("_RimPower", 4.5f);
            mat.SetFloat("_RimStrength", 0.55f);
            mat.SetColor("_RimShadeColor", new Color(0.76f, 0.70f, 0.73f, 1f));
            mat.SetFloat("_RimShadeStrength", 0.25f);
            mat.SetFloat("_SpecStrength", 0.65f);
            mat.SetFloat("_SpecPower", 72f);
            mat.SetFloat("_CumSpread", 1.5f);
            mat.SetFloat("_CumSpreadSoftness", 0.22f);
            mat.SetVector("_CumPlugPush", Vector4.zero);

            mat.renderQueue = 3005;
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            Debug.Log($"CUM_EFFECT_MAT: Built {CumMilkMaterialPath} shader={mat.shader.name} queue={mat.renderQueue} matCap={(mat.GetTexture("_MatCapTex") != null)}");
            return mat;
        }

        private static Mesh BuildPivotedJetMesh()
        {
            GameObject fbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CumMilkFbxPath);
            if (fbxPrefab == null)
                throw new FileNotFoundException("GPZ_Milk.fbx prefab failed to load.");

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(fbxPrefab);
            try
            {
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                inst.transform.localScale = Vector3.one;

                SkinnedMeshRenderer jetSmr = FindNamedChildSmr(inst, "GPZ_Jet");
                if (jetSmr == null || jetSmr.sharedMesh == null)
                    throw new InvalidOperationException("GPZ_Jet SkinnedMeshRenderer not found inside GPZ_Milk.fbx.");

                Mesh srcMesh = jetSmr.sharedMesh;
                int vCount = srcMesh.vertexCount;
                int idxRetract = srcMesh.GetBlendShapeIndex("Retract");
                int idxDroop = srcMesh.GetBlendShapeIndex("Droop");
                if (idxRetract < 0)
                    throw new InvalidOperationException("GPZ_Jet missing Retract BlendShape.");

                // Compute world-space rest vertices and nozzle origin (matching GPZPlugin.Cum.cs JetHide + JetBaseFromRetract)
                Matrix4x4 l2w = jetSmr.transform.localToWorldMatrix;
                Vector3[] srcVerts = srcMesh.vertices;
                Vector3[] srcNormals = srcMesh.normals;
                Vector4[] srcTangents = srcMesh.tangents;

                Vector3[] dvRetract = new Vector3[vCount];
                Vector3[] dnDummy = new Vector3[vCount];
                Vector3[] dtDummy = new Vector3[vCount];
                srcMesh.GetBlendShapeFrameVertices(idxRetract, srcMesh.GetBlendShapeFrameCount(idxRetract) - 1, dvRetract, dnDummy, dtDummy);

                Vector3 hideLocal = Vector3.zero;
                for (int i = 0; i < vCount; i++)
                    hideLocal += srcVerts[i] + dvRetract[i];
                hideLocal /= Mathf.Max(1, vCount);

                Vector3 nozzleWorld = l2w.MultiplyPoint3x4(hideLocal) + inst.transform.TransformVector(GpzJetBaseFromRetract);

                // Measure natural emission axis (+forward) from nozzle to rest jet centroid
                Vector3 restCentroidW = Vector3.zero;
                for (int i = 0; i < vCount; i++)
                    restCentroidW += l2w.MultiplyPoint3x4(srcVerts[i]);
                restCentroidW /= Mathf.Max(1, vCount);

                Vector3 jetForwardW = restCentroidW - nozzleWorld;
                if (jetForwardW.sqrMagnitude < 1e-6f)
                    jetForwardW = Vector3.up;
                jetForwardW.Normalize();

                // Measure Droop direction so local -Y matches gravity droop
                Vector3 droopDirW = Vector3.down;
                if (idxDroop >= 0)
                {
                    Vector3[] dvDroop = new Vector3[vCount];
                    srcMesh.GetBlendShapeFrameVertices(idxDroop, srcMesh.GetBlendShapeFrameCount(idxDroop) - 1, dvDroop, dnDummy, dtDummy);
                    Vector3 meanDroopW = Vector3.zero;
                    for (int i = 0; i < vCount; i++)
                        meanDroopW += l2w.MultiplyVector(dvDroop[i]);
                    meanDroopW /= Mathf.Max(1, vCount);
                    if (meanDroopW.sqrMagnitude > 1e-8f)
                        droopDirW = meanDroopW.normalized;
                }

                // Orthonormal nozzle frame: +Z = jetForwardW, -Y = droopDirW (projected perp to +Z)
                Vector3 jetUpW = -droopDirW - jetForwardW * Vector3.Dot(-droopDirW, jetForwardW);
                if (jetUpW.sqrMagnitude < 1e-6f)
                {
                    jetUpW = Vector3.up - jetForwardW * Vector3.Dot(Vector3.up, jetForwardW);
                    if (jetUpW.sqrMagnitude < 1e-6f)
                        jetUpW = Vector3.forward - jetForwardW * Vector3.Dot(Vector3.forward, jetForwardW);
                }
                jetUpW.Normalize();
                Quaternion nozzleRot = Quaternion.LookRotation(jetForwardW, jetUpW);
                Matrix4x4 worldToNozzle = Matrix4x4.TRS(nozzleWorld, nozzleRot, Vector3.one).inverse;
                Matrix4x4 srcToNozzle = worldToNozzle * l2w;

                Mesh outMesh = new Mesh { name = "GPZ_Jet_Pivoted" };
                Vector3[] dstVerts = new Vector3[vCount];
                for (int i = 0; i < vCount; i++)
                    dstVerts[i] = srcToNozzle.MultiplyPoint3x4(srcVerts[i]);
                outMesh.vertices = dstVerts;

                if (srcNormals != null && srcNormals.Length == vCount)
                {
                    Vector3[] dstNormals = new Vector3[vCount];
                    for (int i = 0; i < vCount; i++)
                        dstNormals[i] = srcToNozzle.MultiplyVector(srcNormals[i]).normalized;
                    outMesh.normals = dstNormals;
                }
                if (srcTangents != null && srcTangents.Length == vCount)
                {
                    Vector4[] dstTangents = new Vector4[vCount];
                    for (int i = 0; i < vCount; i++)
                    {
                        Vector3 nt = srcToNozzle.MultiplyVector(new Vector3(srcTangents[i].x, srcTangents[i].y, srcTangents[i].z)).normalized;
                        dstTangents[i] = new Vector4(nt.x, nt.y, nt.z, srcTangents[i].w);
                    }
                    outMesh.tangents = dstTangents;
                }
                outMesh.uv = srcMesh.uv;
                // Populate uv2 = (0,0) so VRGame/URP/CumMilk renders 100% of GPZ_Jet cleanly
                outMesh.uv2 = new Vector2[vCount];
                outMesh.subMeshCount = srcMesh.subMeshCount;
                for (int sm = 0; sm < srcMesh.subMeshCount; sm++)
                    outMesh.SetTriangles(srcMesh.GetTriangles(sm), sm);

                // Transform all BlendShapes into nozzle space
                for (int s = 0; s < srcMesh.blendShapeCount; s++)
                {
                    string bsName = srcMesh.GetBlendShapeName(s);
                    int fc = srcMesh.GetBlendShapeFrameCount(s);
                    for (int fr = 0; fr < fc; fr++)
                    {
                        float fw = srcMesh.GetBlendShapeFrameWeight(s, fr);
                        Vector3[] sv = new Vector3[vCount];
                        Vector3[] sn = new Vector3[vCount];
                        Vector3[] st = new Vector3[vCount];
                        srcMesh.GetBlendShapeFrameVertices(s, fr, sv, sn, st);
                        for (int i = 0; i < vCount; i++)
                        {
                            sv[i] = srcToNozzle.MultiplyVector(sv[i]);
                            sn[i] = srcToNozzle.MultiplyVector(sn[i]);
                            st[i] = srcToNozzle.MultiplyVector(st[i]);
                        }
                        outMesh.AddBlendShapeFrame(bsName, fw, sv, sn, st);
                    }
                }

                // Single root bone skinning so SkinnedMeshRenderer drives BlendShapes cleanly
                var bw = new BoneWeight[vCount];
                for (int i = 0; i < vCount; i++)
                    bw[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
                outMesh.boneWeights = bw;
                outMesh.bindposes = new[] { Matrix4x4.identity };
                outMesh.RecalculateBounds();

                string assetPath = $"{CumGeneratedFolder}/GPZ_Jet_Pivoted.asset";
                SaveOrReplaceMeshAsset(outMesh, assetPath);
                Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
                Bounds b = saved.bounds;
                Debug.Log($"CUM_EFFECT_JET: Built {assetPath} verts={saved.vertexCount} shapes={saved.blendShapeCount} boundsMin=({b.min.x:F3},{b.min.y:F3},{b.min.z:F3}) boundsMax=({b.max.x:F3},{b.max.y:F3},{b.max.z:F3})");
                return saved;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        private static GPZCumAnimationProfile.VariantPoolSet[] BuildVariantConformedPoolMeshes()
        {
            GameObject fbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CumMilkFbxPath);
            if (fbxPrefab == null)
                throw new FileNotFoundException("GPZ_Milk.fbx prefab failed to load.");

            var results = new GPZCumAnimationProfile.VariantPoolSet[CumVariantSpecs.Length];

            for (int vi = 0; vi < CumVariantSpecs.Length; vi++)
            {
                var spec = CumVariantSpecs[vi];
                GameObject varPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(spec.prefabPath);
                if (varPrefab == null)
                    throw new FileNotFoundException("Body variant prefab not found: " + spec.prefabPath);

                GameObject charInst = (GameObject)PrefabUtility.InstantiatePrefab(varPrefab);
                GameObject milkInst = (GameObject)PrefabUtility.InstantiatePrefab(fbxPrefab);
                try
                {
                    charInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    charInst.transform.localScale = Vector3.one;

                    var sb = charInst.GetComponent<SoftBodyBreastController>() ?? charInst.GetComponentInChildren<SoftBodyBreastController>(true);
                    var gpz = charInst.GetComponent<GPZOpenXRContactBridge>() ?? charInst.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    SkinnedMeshRenderer bodySmr = FindMilltinaBodySmr(charInst);
                    if (bodySmr == null || bodySmr.sharedMesh == null || sb == null || sb.chestBone == null)
                        throw new InvalidOperationException("Missing Milltina_body SMR or SoftBodyBreastController on " + spec.prefabPath);

                    // Calibrate cleavage socket on this body variant's exact rest mesh
                    Transform chest = sb.chestBone;
                    Vector3 socketWorld;
                    if (gpz != null)
                    {
                        gpz.CalibrateCleavageSockets(true);
                        socketWorld = chest.TransformPoint(gpz.CalibratedNormalSocketChest);
                    }
                    else
                    {
                        socketWorld = chest.position + charInst.transform.forward * 0.11f;
                    }

                    // Estimate chest scale relative to GPZ reference avatar (Chest Y ~ 1.0m -> scale ~ 1.0)
                    float chestHeight = Mathf.Max(0.5f, charInst.transform.InverseTransformPoint(chest.position).y);
                    float chestScale = Mathf.Clamp(chestHeight / 0.98f, 0.72f, 1.25f);

                    // Compute exact UPPER CLEAVAGE ROOT (胸の谷間の上部分の付け根) from Milltina's actual breast-weighted mesh!
                    Vector3 breastMidW = (sb.breastLeft != null && sb.breastRight != null)
                        ? 0.5f * (sb.breastLeft.position + sb.breastRight.position)
                        : socketWorld;

                    Animator charAnim = charInst.GetComponent<Animator>() ?? charInst.GetComponentInChildren<Animator>(true);
                    Transform neckBone = (charAnim != null && charAnim.isHuman) ? charAnim.GetBoneTransform(HumanBodyBones.Neck) : null;
                    float neckLimitY = neckBone != null ? neckBone.position.y - 0.035f : breastMidW.y + 0.145f;

                    // Place GPZ_Milk initially at origin with chestScale, then align pool centroid onto upper cleavage root!
                    milkInst.transform.SetPositionAndRotation(Vector3.zero, charInst.transform.rotation);
                    milkInst.transform.localScale = Vector3.one * chestScale;

                    // Bake Milltina_body rest mesh in world space for exact surface conform + 4-bone transfer
                    Mesh bakedBody = new Mesh();
                    Vector3[] bodyWorldVerts;
                    Vector3[] bodyWorldNormals;
                    BoneWeight[] bodyBoneWeights = bodySmr.sharedMesh.boneWeights;
                    Transform[] bodyBones = bodySmr.bones;
                    try
                    {
                        bodySmr.BakeMesh(bakedBody, true);
                        Matrix4x4 bodyL2w = bodySmr.transform.localToWorldMatrix;
                        Vector3[] bv = bakedBody.vertices;
                        Vector3[] bn = bakedBody.normals;
                        bodyWorldVerts = new Vector3[bv.Length];
                        bodyWorldNormals = new Vector3[bv.Length];
                        for (int i = 0; i < bv.Length; i++)
                        {
                            bodyWorldVerts[i] = bodyL2w.MultiplyPoint3x4(bv[i]);
                            bodyWorldNormals[i] = (bn != null && bn.Length == bv.Length)
                                ? bodyL2w.MultiplyVector(bn[i]).normalized
                                : Vector3.forward;
                        }
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(bakedBody);
                    }

                    // Measure top edge of breast-weighted midline skin to locate exact upper cleavage root!
                    var breastBoneIdxSet = new HashSet<int>();
                    for (int bi = 0; bi < bodyBones.Length; bi++)
                    {
                        if (bodyBones[bi] != null && bodyBones[bi].name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0)
                            breastBoneIdxSet.Add(bi);
                    }
                    float topBreastRootY = breastMidW.y + 0.075f;
                    bool foundBreastTop = false;
                    for (int i = 0; i < bodyWorldVerts.Length; i++)
                    {
                        Vector3 vW = bodyWorldVerts[i];
                        if (Mathf.Abs(vW.x - breastMidW.x) > 0.055f || vW.z < chest.position.z + 0.03f || vW.y > neckLimitY)
                            continue;
                        BoneWeight bw = bodyBoneWeights[i];
                        float breastW =
                            (breastBoneIdxSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                            (breastBoneIdxSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                            (breastBoneIdxSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                            (breastBoneIdxSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (breastW >= 0.15f)
                        {
                            if (!foundBreastTop || vW.y > topBreastRootY)
                            {
                                topBreastRootY = vW.y;
                                foundBreastTop = true;
                            }
                        }
                    }
                    float upperCleavageY = Mathf.Min(neckLimitY - 0.020f, Mathf.Lerp(breastMidW.y, topBreastRootY, 0.78f));
                    Vector3 cleavageAimW = new Vector3(breastMidW.x, upperCleavageY, Mathf.Max(socketWorld.z, breastMidW.z + 0.08f));

                    // Restrict candidate body vertices strictly to chest/upper-breast front region (excludes Neck/Head!)
                    var bodyRegionIndices = new List<int>(4096);
                    float maxChestY = neckLimitY;
                    float minChestY = breastMidW.y - 0.08f;
                    Bounds chestRegion = new Bounds(new Vector3(breastMidW.x, upperCleavageY, breastMidW.z + 0.06f), new Vector3(0.34f, 0.26f, 0.28f));
                    for (int i = 0; i < bodyWorldVerts.Length; i++)
                    {
                        Vector3 bw = bodyWorldVerts[i];
                        if (bw.y >= minChestY && bw.y <= maxChestY && bw.z >= chest.position.z && chestRegion.Contains(bw))
                            bodyRegionIndices.Add(i);
                    }
                    if (bodyRegionIndices.Count < 50)
                    {
                        for (int i = 0; i < bodyWorldVerts.Length; i++)
                            bodyRegionIndices.Add(i);
                    }

                    SkinnedMeshRenderer poolASmr = FindNamedChildSmr(milkInst, "GPZ_Pool_A");
                    SkinnedMeshRenderer poolBSmr = FindNamedChildSmr(milkInst, "GPZ_Pool_B");
                    if (poolASmr == null || poolBSmr == null)
                        throw new InvalidOperationException("GPZ_Pool_A or GPZ_Pool_B missing inside GPZ_Milk.fbx.");

                    // Align GPZ_Pool_A/B centroid in ALL 3 axes directly onto Milltina's upper cleavage root!
                    Vector3 poolCenterW = ComputeCombinedBoundsCenter(poolASmr, poolBSmr);
                    int nearestCenterIdx = FindNearestVertexIndex(cleavageAimW, bodyWorldVerts, bodyRegionIndices);
                    Vector3 targetFrontW = bodyWorldVerts[nearestCenterIdx];
                    Vector3 fullShift = new Vector3(breastMidW.x - poolCenterW.x, targetFrontW.y - poolCenterW.y, targetFrontW.z - poolCenterW.z);
                    milkInst.transform.position += fullShift;

                    Debug.Log($"CUM_EFFECT_UPPER_CLEAVAGE: Variant={spec.suffix} breastMidY={breastMidW.y:F3} topBreastRootY={topBreastRootY:F3} upperCleavageY={upperCleavageY:F3} targetFront={targetFrontW} neckLimY={neckLimitY:F3}");

                    string pathA = $"{CumGeneratedFolder}/GPZ_PoolA_{spec.suffix}.asset";
                    string pathB = $"{CumGeneratedFolder}/GPZ_PoolB_{spec.suffix}.asset";

                    Mesh meshA = BuildConformedSkinnedPoolMesh(
                        poolASmr, charInst.transform, bodyWorldVerts, bodyWorldNormals, bodyBoneWeights, bodyBones,
                        bodyRegionIndices, $"GPZ_PoolA_{spec.suffix}", pathA, out string[] bonesA, out float minClearA, out float maxClearA);
                    Mesh meshB = BuildConformedSkinnedPoolMesh(
                        poolBSmr, charInst.transform, bodyWorldVerts, bodyWorldNormals, bodyBoneWeights, bodyBones,
                        bodyRegionIndices, $"GPZ_PoolB_{spec.suffix}", pathB, out string[] bonesB, out float minClearB, out float maxClearB);

                    results[vi] = new GPZCumAnimationProfile.VariantPoolSet
                    {
                        bodyShape = spec.shape,
                        poolAMesh = meshA,
                        poolABoneNames = bonesA,
                        poolARootBoneName = chest.name,
                        poolBMesh = meshB,
                        poolBBoneNames = bonesB,
                        poolBRootBoneName = chest.name,
                    };

                    Debug.Log($"CUM_EFFECT_POOL: Variant={spec.suffix} PoolA(verts={meshA.vertexCount},bones={bonesA.Length},clr={minClearA * 1000f:F1}..{maxClearA * 1000f:F1}mm) PoolB(verts={meshB.vertexCount},bones={bonesB.Length},clr={minClearB * 1000f:F1}..{maxClearB * 1000f:F1}mm)");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(milkInst);
                    UnityEngine.Object.DestroyImmediate(charInst);
                }
            }

            return results;
        }

        private static GPZCumAnimationProfile.VariantPoolSet BuildPartnerSubNavelPoolMeshes()
        {
            GameObject fbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CumMilkFbxPath);
            GameObject partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CumPartnerPrefabPath);
            if (fbxPrefab == null)
                throw new FileNotFoundException("GPZ_Milk.fbx prefab failed to load.");
            if (partnerPrefab == null)
                throw new FileNotFoundException("Partner prefab not found: " + CumPartnerPrefabPath);

            GameObject partnerInst = (GameObject)PrefabUtility.InstantiatePrefab(partnerPrefab);
            GameObject milkInst = (GameObject)PrefabUtility.InstantiatePrefab(fbxPrefab);
            try
            {
                partnerInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                partnerInst.transform.localScale = Vector3.one;

                Animator pAnim = partnerInst.GetComponent<Animator>() ?? partnerInst.GetComponentInChildren<Animator>(true);
                Transform pHips = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.Hips) : null;
                Transform pSpine = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.Spine) : null;
                SkinnedMeshRenderer partnerSmr = FindMilltinaBodySmr(partnerInst);
                if (partnerSmr == null || partnerSmr.sharedMesh == null || pHips == null)
                    throw new InvalidOperationException("Missing body SMR or Hips bone on partner prefab: " + CumPartnerPrefabPath);

                Vector3 hipsW = pHips.position;
                Vector3 spineW = pSpine != null ? pSpine.position : (hipsW + Vector3.up * 0.14f);
                // Anatomically below the partner's navel (lower abdomen strictly above thigh crease so leg spread never stretches pool!)
                float subNavelY = Mathf.Lerp(hipsW.y, spineW.y, 0.50f);

                // Detect partner's TRUE native anatomical forward via LeftFoot -> LeftToes (matches SupinePartnerPlacementTool.cs L434-440!
                // Superhero_Male_HeadlessNoShorts_v02 faces -Z in its native upright prefab, NOT +Z!)
                Vector3 natFwd = Vector3.forward;
                Transform pFootL = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
                Transform pToesL = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.LeftToes) : null;
                if (pFootL != null && pToesL != null)
                {
                    Vector3 ft = pToesL.position - pFootL.position;
                    ft.y = 0f;
                    if (ft.sqrMagnitude > 1e-6f)
                        natFwd = ft.normalized;
                }
                Vector3 natRight = Vector3.Cross(Vector3.up, natFwd);
                if (natRight.sqrMagnitude > 1e-6f) natRight.Normalize();
                else natRight = Vector3.right;

                Mesh bakedPartner = new Mesh();
                Vector3[] partnerWorldVerts;
                Vector3[] partnerWorldNormals;
                BoneWeight[] partnerBoneWeights = partnerSmr.sharedMesh.boneWeights;
                Transform[] partnerBones = partnerSmr.bones;
                try
                {
                    partnerSmr.BakeMesh(bakedPartner, true);
                    Matrix4x4 pL2w = partnerSmr.transform.localToWorldMatrix;
                    Vector3[] pv = bakedPartner.vertices;
                    Vector3[] pn = bakedPartner.normals;
                    partnerWorldVerts = new Vector3[pv.Length];
                    partnerWorldNormals = new Vector3[pv.Length];
                    for (int i = 0; i < pv.Length; i++)
                    {
                        partnerWorldVerts[i] = pL2w.MultiplyPoint3x4(pv[i]);
                        partnerWorldNormals[i] = (pn != null && pn.Length == pv.Length)
                            ? pL2w.MultiplyVector(pn[i]).normalized
                            : natFwd;
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(bakedPartner);
                }

                // Restrict candidate vertices strictly to FRONT torso/abdomen (pelvis/spine only; exclude back & thigh/leg/arm bones!)
                var legOrLimbBoneIdx = new HashSet<int>();
                for (int bi = 0; bi < partnerBones.Length; bi++)
                {
                    if (partnerBones[bi] == null) continue;
                    string bn = partnerBones[bi].name;
                    if (bn.IndexOf("thigh", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        bn.IndexOf("calf", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        bn.IndexOf("leg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        bn.IndexOf("arm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        bn.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        legOrLimbBoneIdx.Add(bi);
                    }
                }

                var bellyIndices = new List<int>(2048);
                Bounds bellyBounds = new Bounds(
                    new Vector3(hipsW.x, subNavelY + 0.02f, hipsW.z) + natFwd * 0.10f,
                    new Vector3(0.28f, 0.24f, 0.26f));
                for (int i = 0; i < partnerWorldVerts.Length; i++)
                {
                    Vector3 v = partnerWorldVerts[i];
                    float fwdDot = Vector3.Dot(v - hipsW, natFwd);
                    float nrmDot = Vector3.Dot(partnerWorldNormals[i], natFwd);
                    if (v.y < hipsW.y + 0.01f || fwdDot < 0.02f || nrmDot < 0.20f || !bellyBounds.Contains(v))
                        continue;
                    BoneWeight bw = partnerBoneWeights[i];
                    float limbW =
                        (legOrLimbBoneIdx.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                        (legOrLimbBoneIdx.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                        (legOrLimbBoneIdx.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                        (legOrLimbBoneIdx.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (limbW < 0.05f)
                        bellyIndices.Add(i);
                }
                if (bellyIndices.Count < 30)
                    throw new InvalidOperationException($"Partner front sub-navel abdomen vertices too few ({bellyIndices.Count}) along natFwd={natFwd}.");

                Vector3 subNavelAimW = new Vector3(hipsW.x, subNavelY, hipsW.z) + natFwd * 0.25f;
                int bellyCenterIdx = FindNearestVertexIndex(subNavelAimW, partnerWorldVerts, bellyIndices);
                Vector3 targetBellyW = partnerWorldVerts[bellyCenterIdx];
                float frontDot = Vector3.Dot(targetBellyW - hipsW, natFwd);
                if (frontDot < 0.05f)
                    throw new InvalidOperationException($"Partner targetBellyW={targetBellyW} is not on front abdomen (frontDot={frontDot:F3} along natFwd={natFwd}).");

                // Orient GPZ_Milk (+Z front) to face outward along partner's true front natFwd (becomes world +Y when supine!)
                milkInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.LookRotation(natFwd, Vector3.up));
                milkInst.transform.localScale = Vector3.one * 0.95f;

                SkinnedMeshRenderer poolASmr = FindNamedChildSmr(milkInst, "GPZ_Pool_A");
                SkinnedMeshRenderer poolBSmr = FindNamedChildSmr(milkInst, "GPZ_Pool_B");
                if (poolASmr == null || poolBSmr == null)
                    throw new InvalidOperationException("GPZ_Pool_A or GPZ_Pool_B missing inside GPZ_Milk.fbx.");

                Vector3 poolCenterW = ComputeCombinedBoundsCenter(poolASmr, poolBSmr);
                Vector3 targetMidW = targetBellyW - natRight * Vector3.Dot(targetBellyW - hipsW, natRight);
                Vector3 shift = targetMidW - poolCenterW;
                milkInst.transform.position += shift;

                string pathA = $"{CumGeneratedFolder}/GPZ_PoolA_PartnerSubNavel.asset";
                string pathB = $"{CumGeneratedFolder}/GPZ_PoolB_PartnerSubNavel.asset";

                Mesh meshA = BuildConformedSkinnedPoolMesh(
                    poolASmr, partnerInst.transform, partnerWorldVerts, partnerWorldNormals, partnerBoneWeights, partnerBones,
                    bellyIndices, "GPZ_PoolA_PartnerSubNavel", pathA, out string[] bonesA, out float minClearA, out float maxClearA);
                Mesh meshB = BuildConformedSkinnedPoolMesh(
                    poolBSmr, partnerInst.transform, partnerWorldVerts, partnerWorldNormals, partnerBoneWeights, partnerBones,
                    bellyIndices, "GPZ_PoolB_PartnerSubNavel", pathB, out string[] bonesB, out float minClearB, out float maxClearB);

                Debug.Log($"CUM_EFFECT_PARTNER_POOL: natFwd={natFwd} frontDot={frontDot:F3}m hips={hipsW} spine={spineW} subNavelY={subNavelY:F3} targetBelly={targetBellyW} bellyVerts={bellyIndices.Count} PoolA(verts={meshA.vertexCount},bones={string.Join(",", bonesA)},clr={minClearA * 1000f:F1}..{maxClearA * 1000f:F1}mm) PoolB(verts={meshB.vertexCount},bones={string.Join(",", bonesB)})");

                return new GPZCumAnimationProfile.VariantPoolSet
                {
                    bodyShape = MilltinaNoBraBodyShape.NoBra_Big100_Cow100,
                    poolAMesh = meshA,
                    poolABoneNames = bonesA,
                    poolARootBoneName = pHips.name,
                    poolBMesh = meshB,
                    poolBBoneNames = bonesB,
                    poolBRootBoneName = pHips.name,
                };
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(milkInst);
                UnityEngine.Object.DestroyImmediate(partnerInst);
            }
        }

        private static Mesh BuildConformedSkinnedPoolMesh(
            SkinnedMeshRenderer poolSmr,
            Transform charRoot,
            Vector3[] bodyWorldVerts,
            Vector3[] bodyWorldNormals,
            BoneWeight[] bodyBoneWeights,
            Transform[] bodyBones,
            List<int> bodyRegionIndices,
            string meshName,
            string assetPath,
            out string[] usedBoneNames,
            out float minClearanceM,
            out float maxClearanceM)
        {
            Mesh srcMesh = poolSmr.sharedMesh;
            int vCount = srcMesh.vertexCount;

            // Bake rest pose vertices of pool in world space
            Mesh bakedPool = new Mesh();
            Vector3[] poolWorldVerts;
            Vector3[] poolWorldNormals;
            Vector4[] poolSrcTangents = srcMesh.tangents;
            Matrix4x4 poolL2w = poolSmr.transform.localToWorldMatrix;
            try
            {
                poolSmr.BakeMesh(bakedPool, true);
                Vector3[] pv = bakedPool.vertices;
                Vector3[] pn = bakedPool.normals;
                poolWorldVerts = new Vector3[vCount];
                poolWorldNormals = new Vector3[vCount];
                for (int i = 0; i < vCount; i++)
                {
                    poolWorldVerts[i] = poolL2w.MultiplyPoint3x4(pv[i]);
                    poolWorldNormals[i] = (pn != null && pn.Length == vCount)
                        ? poolL2w.MultiplyVector(pn[i]).normalized
                        : Vector3.forward;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bakedPool);
            }

            // Conform vertices gently to breast skin surface (+1.5mm..+10mm) & transfer exact 4-bone weights
            var newBones = new List<Transform>(16);
            var boneRemap = new Dictionary<int, int>(16);
            int MapBone(int bodyBoneIdx, float w)
            {
                if (w <= 0f || bodyBoneIdx < 0 || bodyBoneIdx >= bodyBones.Length || bodyBones[bodyBoneIdx] == null)
                    return 0;
                if (!boneRemap.TryGetValue(bodyBoneIdx, out int mapped))
                {
                    mapped = newBones.Count;
                    newBones.Add(bodyBones[bodyBoneIdx]);
                    boneRemap[bodyBoneIdx] = mapped;
                }
                return mapped;
            }

            Matrix4x4 worldToChar = charRoot.worldToLocalMatrix;
            Vector3[] dstVerts = new Vector3[vCount];
            Vector3[] conformedWorldVerts = new Vector3[vCount];
            Vector3[] dstNormals = new Vector3[vCount];
            BoneWeight[] dstWeights = new BoneWeight[vCount];

            minClearanceM = float.MaxValue;
            maxClearanceM = float.MinValue;
            const float MinProudMeters = 0.0015f;
            const float MaxProudMeters = 0.0070f;

            // Two-pass relative thickness conform: preserves sculpted droplet volume while hugging every variant's breast skin!
            int[] nearestIdx = new int[vCount];
            float[] rawSignedH = new float[vCount];
            float minRawH = float.MaxValue;
            float maxRawH = float.MinValue;
            for (int i = 0; i < vCount; i++)
            {
                Vector3 pw = poolWorldVerts[i];
                int best = FindNearestVertexIndex(pw, bodyWorldVerts, bodyRegionIndices);
                nearestIdx[i] = best;
                Vector3 bPos = bodyWorldVerts[best];
                Vector3 bNrm = bodyWorldNormals[best];
                if (bNrm.sqrMagnitude < 1e-6f) bNrm = Vector3.forward;
                float sh = Vector3.Dot(pw - bPos, bNrm);
                rawSignedH[i] = sh;
                if (sh < minRawH) minRawH = sh;
                if (sh > maxRawH) maxRawH = sh;
            }
            float rawSpan = Mathf.Max(0.004f, maxRawH - minRawH);

            for (int i = 0; i < vCount; i++)
            {
                Vector3 pw = poolWorldVerts[i];
                int best = nearestIdx[i];
                Vector3 bPos = bodyWorldVerts[best];
                Vector3 bNrm = bodyWorldNormals[best];
                if (bNrm.sqrMagnitude < 1e-6f) bNrm = Vector3.forward;

                float signedH = rawSignedH[i];
                Vector3 tangentDelta = (pw - bPos) - bNrm * signedH;
                float rel01 = Mathf.Clamp01((signedH - minRawH) / rawSpan);
                float targetH = Mathf.Lerp(MinProudMeters, MaxProudMeters, rel01);
                Vector3 conformedW = bPos + tangentDelta * 0.85f + bNrm * targetH;
                conformedWorldVerts[i] = conformedW;

                minClearanceM = Mathf.Min(minClearanceM, targetH);
                maxClearanceM = Mathf.Max(maxClearanceM, targetH);

                dstVerts[i] = worldToChar.MultiplyPoint3x4(conformedW);
                dstNormals[i] = worldToChar.MultiplyVector(poolWorldNormals[i]).normalized;

                BoneWeight bw = bodyBoneWeights[best];
                dstWeights[i] = new BoneWeight
                {
                    boneIndex0 = MapBone(bw.boneIndex0, bw.weight0), weight0 = bw.weight0,
                    boneIndex1 = MapBone(bw.boneIndex1, bw.weight1), weight1 = bw.weight1,
                    boneIndex2 = MapBone(bw.boneIndex2, bw.weight2), weight2 = bw.weight2,
                    boneIndex3 = MapBone(bw.boneIndex3, bw.weight3), weight3 = bw.weight3,
                };
            }

            if (newBones.Count == 0)
            {
                newBones.Add(charRoot);
                for (int i = 0; i < vCount; i++)
                    dstWeights[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            }

            Matrix4x4[] bindposes = new Matrix4x4[newBones.Count];
            usedBoneNames = new string[newBones.Count];
            for (int b = 0; b < newBones.Count; b++)
            {
                bindposes[b] = newBones[b].worldToLocalMatrix * charRoot.localToWorldMatrix;
                usedBoneNames[b] = newBones[b].name;
            }

            Mesh outMesh = new Mesh { name = meshName };
            outMesh.vertices = dstVerts;
            outMesh.normals = dstNormals;
            if (poolSrcTangents != null && poolSrcTangents.Length == vCount)
            {
                Matrix4x4 srcToChar = worldToChar * poolL2w;
                Vector4[] dstTangents = new Vector4[vCount];
                for (int i = 0; i < vCount; i++)
                {
                    Vector3 nt = srcToChar.MultiplyVector(new Vector3(poolSrcTangents[i].x, poolSrcTangents[i].y, poolSrcTangents[i].z)).normalized;
                    dstTangents[i] = new Vector4(nt.x, nt.y, nt.z, poolSrcTangents[i].w);
                }
                outMesh.tangents = dstTangents;
            }
            outMesh.uv = srcMesh.uv;
            outMesh.subMeshCount = srcMesh.subMeshCount;
            int[] ufParent = new int[vCount];
            for (int i = 0; i < vCount; i++) ufParent[i] = i;
            int UfFind(int x)
            {
                while (ufParent[x] != x)
                {
                    ufParent[x] = ufParent[ufParent[x]];
                    x = ufParent[x];
                }
                return x;
            }
            void UfUnion(int a, int b)
            {
                int ra = UfFind(a);
                int rb = UfFind(b);
                if (ra != rb) ufParent[rb] = ra;
            }

            for (int sm = 0; sm < srcMesh.subMeshCount; sm++)
            {
                int[] tris = srcMesh.GetTriangles(sm);
                outMesh.SetTriangles(tris, sm);
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    UfUnion(tris[t], tris[t + 1]);
                    UfUnion(tris[t + 1], tris[t + 2]);
                }
            }

            // Compute per-droplet-island radial spread UV2 + skin-hugging SpreadCollapse BlendShape
            var clusterSumW = new Dictionary<int, Vector3>(32);
            var clusterCount = new Dictionary<int, int>(32);
            var clusterOrder = new Dictionary<int, int>(32);
            int[] vertClusterRoot = new int[vCount];
            for (int i = 0; i < vCount; i++)
            {
                int r = UfFind(i);
                vertClusterRoot[i] = r;
                if (!clusterCount.TryGetValue(r, out int cnt))
                {
                    clusterOrder[r] = clusterCount.Count;
                    clusterSumW[r] = conformedWorldVerts[i];
                    clusterCount[r] = 1;
                }
                else
                {
                    clusterSumW[r] += conformedWorldVerts[i];
                    clusterCount[r] = cnt + 1;
                }
            }

            var clusterCoreW = new Dictionary<int, Vector3>(clusterCount.Count);
            var clusterCoreChar = new Dictionary<int, Vector3>(clusterCount.Count);
            var clusterMaxR = new Dictionary<int, float>(clusterCount.Count);
            foreach (var kv in clusterCount)
            {
                int r = kv.Key;
                Vector3 meanW = clusterSumW[r] / Mathf.Max(1, kv.Value);
                int cBodyIdx = FindNearestVertexIndex(meanW, bodyWorldVerts, bodyRegionIndices);
                Vector3 cNrm = bodyWorldNormals[cBodyIdx];
                if (cNrm.sqrMagnitude < 1e-6f) cNrm = Vector3.forward;
                Vector3 coreW = bodyWorldVerts[cBodyIdx] + cNrm * MinProudMeters;
                clusterCoreW[r] = coreW;
                clusterCoreChar[r] = worldToChar.MultiplyPoint3x4(coreW);
                clusterMaxR[r] = 0.008f;
            }
            for (int i = 0; i < vCount; i++)
            {
                int r = vertClusterRoot[i];
                float d = Vector3.Distance(conformedWorldVerts[i], clusterCoreW[r]);
                if (d > clusterMaxR[r]) clusterMaxR[r] = d;
            }

            Vector2[] uv2 = new Vector2[vCount];
            Vector3[] dvSpreadCollapse = new Vector3[vCount];
            Vector3[] zeroNormals = new Vector3[vCount];
            Vector3[] zeroTangents = new Vector3[vCount];
            for (int i = 0; i < vCount; i++)
            {
                int r = vertClusterRoot[i];
                float d = Vector3.Distance(conformedWorldVerts[i], clusterCoreW[r]);
                float rNorm = Mathf.Clamp01(d / Mathf.Max(0.008f, clusterMaxR[r]));
                float seed01 = (clusterOrder[r] * 0.371f) % 1.0f;
                uv2[i] = new Vector2(rNorm, seed01);
                dvSpreadCollapse[i] = (clusterCoreChar[r] - dstVerts[i]) * 0.90f;
            }
            outMesh.uv2 = uv2;

            // Preserve all pool BlendShapes (Seed, Less, Drip) transformed into character root space
            Matrix4x4 bsToChar = worldToChar * poolL2w;
            for (int s = 0; s < srcMesh.blendShapeCount; s++)
            {
                string bsName = srcMesh.GetBlendShapeName(s);
                int fc = srcMesh.GetBlendShapeFrameCount(s);
                for (int fr = 0; fr < fc; fr++)
                {
                    float fw = srcMesh.GetBlendShapeFrameWeight(s, fr);
                    Vector3[] sv = new Vector3[vCount];
                    Vector3[] sn = new Vector3[vCount];
                    Vector3[] st = new Vector3[vCount];
                    srcMesh.GetBlendShapeFrameVertices(s, fr, sv, sn, st);
                    for (int i = 0; i < vCount; i++)
                    {
                        sv[i] = bsToChar.MultiplyVector(sv[i]);
                        sn[i] = bsToChar.MultiplyVector(sn[i]);
                        st[i] = bsToChar.MultiplyVector(st[i]);
                    }
                    outMesh.AddBlendShapeFrame(bsName, fw, sv, sn, st);
                }
            }
            outMesh.AddBlendShapeFrame("SpreadCollapse", 100f, dvSpreadCollapse, zeroNormals, zeroTangents);

            outMesh.boneWeights = dstWeights;
            outMesh.bindposes = bindposes;
            outMesh.RecalculateBounds();

            SaveOrReplaceMeshAsset(outMesh, assetPath);
            return AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
        }

        private static GPZCumAnimationProfile BuildOrUpdateCumAnimProfile(
            Material milkMat,
            Mesh jetMesh,
            GPZCumAnimationProfile.VariantPoolSet[] variantPools,
            GPZCumAnimationProfile.VariantPoolSet partnerSubNavelPool)
        {
            AnimationClip execClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(CumExecClipPath);
            AnimationClip stayClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(CumStayClipPath);
            AnimationClip clearClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(CumClearClipPath);
            if (execClip == null || stayClip == null || clearClip == null)
                throw new FileNotFoundException("Missing GPZ_Cum_Exec/Stay/Clear.anim under " + CumRootFolder + "/Clips/");

            GPZCumAnimationProfile prof = AssetDatabase.LoadAssetAtPath<GPZCumAnimationProfile>(CumAnimProfilePath);
            if (prof == null)
            {
                prof = ScriptableObject.CreateInstance<GPZCumAnimationProfile>();
                AssetDatabase.CreateAsset(prof, CumAnimProfilePath);
            }

            prof.milkMaterial = milkMat;
            prof.jetMesh = jetMesh;
            prof.jetScale = 1.0f;
            prof.jetNozzleLocalOffset = Vector3.zero;
            prof.variantPools = variantPools;
            prof.partnerSubNavelPool = partnerSubNavelPool;
            prof.execPhase = ExtractPhaseCurves(execClip);
            prof.stayPhase = ExtractPhaseCurves(stayClip);
            prof.clearPhase = ExtractPhaseCurves(clearClip);

            EditorUtility.SetDirty(prof);
            AssetDatabase.SaveAssets();
            Debug.Log($"CUM_EFFECT_PROFILE: Saved {CumAnimProfilePath} Exec={prof.execPhase.durationSec:F2}s Stay={prof.stayPhase.durationSec:F2}s Clear={prof.clearPhase.durationSec:F2}s Variants={prof.variantPools.Length} PartnerSubNavel={prof.HasPartnerSubNavelPool}");
            return prof;
        }

        private static GPZCumAnimationProfile.PhaseCurveSet ExtractPhaseCurves(AnimationClip clip)
        {
            var phase = new GPZCumAnimationProfile.PhaseCurveSet
            {
                durationSec = Mathf.Max(0.05f, clip.length),
                jet = new GPZCumAnimationProfile.MeshChannelCurves(),
                poolA = new GPZCumAnimationProfile.MeshChannelCurves(),
                poolB = new GPZCumAnimationProfile.MeshChannelCurves(),
            };

            var bindings = AnimationUtility.GetCurveBindings(clip);
            foreach (var b in bindings)
            {
                AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
                if (curve == null) continue;
                AnimationCurve clone = new AnimationCurve(curve.keys);

                GPZCumAnimationProfile.MeshChannelCurves ch = null;
                bool isJet = false;
                if (b.path.EndsWith("GPZ_Jet", StringComparison.Ordinal)) { ch = phase.jet; isJet = true; }
                else if (b.path.EndsWith("GPZ_Pool_A", StringComparison.Ordinal)) ch = phase.poolA;
                else if (b.path.EndsWith("GPZ_Pool_B", StringComparison.Ordinal)) ch = phase.poolB;
                if (ch == null) continue;

                switch (b.propertyName)
                {
                    case "m_Enabled": ch.enabled = clone; break;
                    case "blendShape.Retract": if (isJet) ch.shape0 = clone; break;
                    case "blendShape.Droop": if (isJet) ch.shape1 = clone; break;
                    case "blendShape.TipCut": if (isJet) ch.shape2 = clone; break;
                    case "blendShape.Seed": if (!isJet) ch.shape0 = clone; break;
                    case "blendShape.Less": if (!isJet) ch.shape1 = clone; break;
                    case "blendShape.Drip": if (!isJet) ch.shape2 = clone; break;
                    case "material._Color.r": ch.colorR = clone; break;
                    case "material._Color.g": ch.colorG = clone; break;
                    case "material._Color.b": ch.colorB = clone; break;
                    case "material._Color.a": ch.colorA = clone; break;
                }
            }

            return phase;
        }

        private static void VerifyCumEffectInOpenScene(
            PlayableCumEffectController cumCtrl,
            PlayableVoiceAndCountdownController voiceCtrl,
            SettingsMenuController menuCtrl,
            CharacterAppearanceController appCtrl,
            GPZCumAnimationProfile profile)
        {
            const float dt = 1f / 60f;

            // Test 1: Asset & Material completeness gate (VRGame/URP/CumMilk + SpreadCollapse + uv2 on all pools & jet)
            bool hasMatCap = profile != null && profile.milkMaterial != null && profile.milkMaterial.GetTexture("_MatCapTex") != null;
            bool shaderOk = profile != null && profile.milkMaterial != null && profile.milkMaterial.shader != null
                && string.Equals(profile.milkMaterial.shader.name, "VRGame/URP/CumMilk", StringComparison.Ordinal);
            bool spreadDataOk = profile != null && profile.jetMesh != null && profile.jetMesh.uv2 != null && profile.jetMesh.uv2.Length == profile.jetMesh.vertexCount;
            if (spreadDataOk && profile.variantPools != null)
            {
                foreach (var vp in profile.variantPools)
                {
                    if (vp == null || vp.poolAMesh == null || vp.poolBMesh == null
                        || vp.poolAMesh.GetBlendShapeIndex("SpreadCollapse") < 0
                        || vp.poolBMesh.GetBlendShapeIndex("SpreadCollapse") < 0
                        || vp.poolAMesh.uv2 == null || vp.poolAMesh.uv2.Length != vp.poolAMesh.vertexCount
                        || vp.poolBMesh.uv2 == null || vp.poolBMesh.uv2.Length != vp.poolBMesh.vertexCount)
                        spreadDataOk = false;
                }
            }
            if (spreadDataOk && profile.HasPartnerSubNavelPool)
            {
                var pp = profile.partnerSubNavelPool;
                if (pp.poolAMesh.GetBlendShapeIndex("SpreadCollapse") < 0
                    || pp.poolBMesh.GetBlendShapeIndex("SpreadCollapse") < 0
                    || pp.poolAMesh.uv2 == null || pp.poolAMesh.uv2.Length != pp.poolAMesh.vertexCount
                    || pp.poolBMesh.uv2 == null || pp.poolBMesh.uv2.Length != pp.poolBMesh.vertexCount)
                    spreadDataOk = false;
            }
            bool matOk = profile != null
                && profile.IsComplete
                && profile.HasPartnerSubNavelPool
                && shaderOk
                && hasMatCap
                && spreadDataOk;
            bool durOk = Mathf.Abs(cumCtrl.ExecDurationSec - 2.42f) < 0.05f
                && Mathf.Abs(cumCtrl.StayDurationSec - 20.0f) < 0.1f
                && Mathf.Abs(cumCtrl.ClearDurationSec - 0.8f) < 0.05f;
            Debug.Log($"CUM_EFFECT_TEST: Test1_AssetGate={(matOk && durOk ? "PASS" : "FAIL")} isComp={(profile?.IsComplete ?? false)} partnerPool={(profile?.HasPartnerSubNavelPool ?? false)} spreadData={spreadDataOk} ctrlHas={cumCtrl.HasCompleteAssets} jet={(profile?.jetMesh != null)} matCap={hasMatCap} shader={(profile?.milkMaterial?.shader?.name ?? "NULL")} exec={cumCtrl.ExecDurationSec:F2}s stay={cumCtrl.StayDurationSec:F2}s clear={cumCtrl.ClearDurationSec:F2}s variants={(profile?.variantPools?.Length ?? 0)}");

            // Ensure Scene 2 (Lap) is active for Tests 2..6
            menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexLap);

            // Ensure GPZOpenXRContactBridge updates live plug pose once
            var gpz = UnityEngine.Object.FindFirstObjectByType<GPZOpenXRContactBridge>(FindObjectsInactive.Exclude);
            if (gpz != null) gpz.ApplyGPZContactsToRenderer();

            // Clean reset before simulation
            voiceCtrl.ResetDiagnosticsAndState(20261225);
            cumCtrl.ResetTelemetryForTest();

            // Test 2: Single-Press countdown (10s) -> fires Exec at 0.0s -> 3 jet pulses -> Stay
            bool singleTriggered = voiceCtrl.TriggerSinglePressClimax(virtualPlayback: true);
            // Step through 9.95s (still counting down -> cum must still be None)
            for (int f = 0; f < 597; f++)
            {
                voiceCtrl.StepSimulation(dt, virtualPlayback: true);
                cumCtrl.StepSimulation(dt);
            }
            bool beforeZeroHidden = cumCtrl.Phase == PlayableCumEffectController.CumPhase.None && !cumCtrl.IsVisible;

            // Cross 10.0s threshold -> Exec begins!
            for (int f = 0; f < 10; f++)
            {
                voiceCtrl.StepSimulation(dt, virtualPlayback: true);
                cumCtrl.StepSimulation(dt);
            }
            bool singleEnteredExec = cumCtrl.Phase == PlayableCumEffectController.CumPhase.Exec && cumCtrl.TriggerCount == 1;

            // Step through 2.42s Exec and measure peak jet alpha, progressive organic spread & plug-tip alignment
            float maxJetAlphaSingle = 0f;
            float maxPoolAlphaExec = 0f;
            float jetToPlugErrMm = 0f;
            bool measuredJetAlign = false;
            float spreadA_Mid = -1f;
            float collapseA_Mid = -1f;
            for (int f = 0; f < 150; f++)
            {
                voiceCtrl.StepSimulation(dt, virtualPlayback: true);
                cumCtrl.StepSimulation(dt);
                if (cumCtrl.PoolPhase == PlayableCumEffectController.CumPhase.Exec)
                {
                    maxJetAlphaSingle = Mathf.Max(maxJetAlphaSingle, cumCtrl.LastJetAlpha);
                    maxPoolAlphaExec = Mathf.Max(maxPoolAlphaExec, cumCtrl.LastPoolAlpha);
                    if (spreadA_Mid < 0f && cumCtrl.PoolTimeSec >= 0.55f)
                    {
                        spreadA_Mid = cumCtrl.LastPoolASpread01;
                        collapseA_Mid = cumCtrl.LastPoolASpreadCollapse;
                    }
                    if (!measuredJetAlign && cumCtrl.JetVisible && gpz != null && gpz.HasLivePlugPose)
                    {
                        jetToPlugErrMm = Vector3.Distance(cumCtrl.LastJetWorldPos, gpz.LastPlugTipWorld) * 1000f;
                        measuredJetAlign = true;
                    }
                }
            }
            bool spreadProgOk = spreadA_Mid > 0.05f && spreadA_Mid < 0.85f
                && collapseA_Mid > 10f && collapseA_Mid < 95f
                && cumCtrl.LastPoolASpread01 >= 0.99f
                && cumCtrl.LastPoolASpreadCollapse <= 1f;
            bool test2Pass = singleTriggered && beforeZeroHidden && singleEnteredExec
                && maxJetAlphaSingle > 0.5f && maxPoolAlphaExec > 0.5f
                && spreadProgOk
                && cumCtrl.Phase == PlayableCumEffectController.CumPhase.Stay
                && !cumCtrl.JetVisible && cumCtrl.PoolVisible
                && (!measuredJetAlign || jetToPlugErrMm <= 15f);
            Debug.Log($"CUM_EFFECT_TEST: Test2_SinglePressExecAndSpread={(test2Pass ? "PASS" : "FAIL")} before0Hidden={beforeZeroHidden} maxJetA={maxJetAlphaSingle:F2} maxPoolA={maxPoolAlphaExec:F2} spreadMid={spreadA_Mid:F2}(col={collapseA_Mid:F1}) spreadEnd={cumCtrl.LastPoolASpread01:F2} jetPlugErr={jetToPlugErrMm:F1}mm postPhase={cumCtrl.Phase}");

            // Test 3: Stay holds INDEFINITELY (+25s past full 20s Stay + 16s motion resume!)
            for (int f = 0; f < 1500; f++)
            {
                voiceCtrl.StepSimulation(dt, virtualPlayback: true);
                cumCtrl.StepSimulation(dt);
            }
            bool test3Pass = cumCtrl.Phase == PlayableCumEffectController.CumPhase.Stay
                && !cumCtrl.JetVisible && cumCtrl.PoolVisible
                && cumCtrl.LastPoolAlpha > 0.5f
                && cumCtrl.LastPoolADrip > 50f;
            Debug.Log($"CUM_EFFECT_TEST: Test3_StayIndefinite={(test3Pass ? "PASS" : "FAIL")} phase={cumCtrl.Phase} t={cumCtrl.PhaseTimeSec:F1}s poolVis={cumCtrl.PoolVisible} poolA={cumCtrl.LastPoolAlpha:F2} drip={cumCtrl.LastPoolADrip:F1}");

            // Test 4: Right Stick Click Clear (0.8s smooth fade -> None)
            bool clearStarted = cumCtrl.TriggerClear();
            float alphaAtStartClear = cumCtrl.LastPoolAlpha;
            for (int f = 0; f < 24; f++) cumCtrl.StepSimulation(dt); // 0.4s mid-fade
            float alphaAtMidClear = cumCtrl.LastPoolAlpha;
            bool midClearOk = cumCtrl.Phase == PlayableCumEffectController.CumPhase.Clear
                && alphaAtMidClear < alphaAtStartClear && alphaAtMidClear > 0.05f;
            for (int f = 0; f < 30; f++) cumCtrl.StepSimulation(dt); // past 0.8s
            bool endClearOk = cumCtrl.Phase == PlayableCumEffectController.CumPhase.None
                && !cumCtrl.IsVisible && !cumCtrl.JetVisible && !cumCtrl.PoolVisible;
            bool test4Pass = clearStarted && midClearOk && endClearOk;
            Debug.Log($"CUM_EFFECT_TEST: Test4_RightStickClear={(test4Pass ? "PASS" : "FAIL")} startA={alphaAtStartClear:F2} midA={alphaAtMidClear:F2} endPhase={cumCtrl.Phase} vis={cumCtrl.IsVisible}");

            // Test 5: Double-Press immediate Exec -> Stay
            voiceCtrl.ResetDiagnosticsAndState(20261225);
            bool dblTriggered = voiceCtrl.TriggerDoublePressOutburst(virtualPlayback: true);
            cumCtrl.StepSimulation(dt);
            bool dblExecImmediate = cumCtrl.Phase == PlayableCumEffectController.CumPhase.Exec && cumCtrl.JetVisible;
            for (int f = 0; f < 155; f++)
            {
                voiceCtrl.StepSimulation(dt, virtualPlayback: true);
                cumCtrl.StepSimulation(dt);
            }
            bool dblReachedStay = cumCtrl.Phase == PlayableCumEffectController.CumPhase.Stay && !cumCtrl.JetVisible && cumCtrl.PoolVisible;
            bool test5Pass = dblTriggered && dblExecImmediate && dblReachedStay;
            Debug.Log($"CUM_EFFECT_TEST: Test5_DoublePressExec={(test5Pass ? "PASS" : "FAIL")} immExec={dblExecImmediate} postStay={dblReachedStay}");

            // Test 6: Re-Trigger during Stay plays Jet spray ONLY while keeping existing Pool 100% untouched (ZERO blink/reset!)
            int prevTrigCount = cumCtrl.TriggerCount;
            float prevDrip = cumCtrl.LastPoolADrip;
            cumCtrl.TriggerCum();
            bool reTrigJetStarted = cumCtrl.JetActive
                && cumCtrl.JetVisible
                && cumCtrl.PoolPhase == PlayableCumEffectController.CumPhase.Stay
                && cumCtrl.PoolVisible
                && cumCtrl.TriggerCount == prevTrigCount + 1;
            bool poolUntouchedAllFrames = cumCtrl.PoolVisible && cumCtrl.LastPoolAlpha > 0.70f && cumCtrl.LastPoolASpread01 >= 0.99f;
            float minAlphaDuringRetrig = cumCtrl.LastPoolAlpha;
            float minDripDuringRetrig = cumCtrl.LastPoolADrip;
            for (int f = 0; f < 155; f++)
            {
                cumCtrl.StepSimulation(dt);
                if (!cumCtrl.PoolVisible || cumCtrl.PoolPhase != PlayableCumEffectController.CumPhase.Stay || cumCtrl.LastPoolASpread01 < 0.99f)
                    poolUntouchedAllFrames = false;
                minAlphaDuringRetrig = Mathf.Min(minAlphaDuringRetrig, cumCtrl.LastPoolAlpha);
                minDripDuringRetrig = Mathf.Min(minDripDuringRetrig, cumCtrl.LastPoolADrip);
            }
            bool test6Pass = reTrigJetStarted
                && poolUntouchedAllFrames
                && minAlphaDuringRetrig > 0.70f
                && minDripDuringRetrig >= prevDrip - 1f
                && !cumCtrl.JetActive
                && cumCtrl.PoolPhase == PlayableCumEffectController.CumPhase.Stay
                && cumCtrl.PoolVisible;
            Debug.Log($"CUM_EFFECT_TEST: Test6_RetriggerKeepsExistingPool={(test6Pass ? "PASS" : "FAIL")} jetStarted={reTrigJetStarted} poolUntouched={poolUntouchedAllFrames} minA={minAlphaDuringRetrig:F2} minDrip={minDripDuringRetrig:F1}(prev={prevDrip:F1}) postJet={cumCtrl.JetActive} postPool={cumCtrl.PoolPhase}");

            // Test 7: Scenes 0/2/4 upper cleavage root placement & 3-variant Bone4 check
            bool allVariantsOk = true;
            foreach (var spec in CumVariantSpecs)
            {
                var vp = profile.FindVariantPools(spec.shape);
                bool ok = vp != null && vp.poolAMesh != null && vp.poolBMesh != null
                    && vp.poolABoneNames != null && vp.poolABoneNames.Length > 0
                    && vp.poolBBoneNames != null && vp.poolBBoneNames.Length > 0;
                if (!ok) allVariantsOk = false;
            }
            bool bone4Ok = cumCtrl.PoolARenderer != null && cumCtrl.PoolARenderer.quality == SkinQuality.Bone4
                && cumCtrl.PoolBRenderer != null && cumCtrl.PoolBRenderer.quality == SkinQuality.Bone4
                && cumCtrl.JetRenderer != null && cumCtrl.JetRenderer.quality == SkinQuality.Bone4;

            var sbChk = UnityEngine.Object.FindFirstObjectByType<SoftBodyBreastController>(FindObjectsInactive.Exclude);
            Vector3 bMidChk = (sbChk != null && sbChk.breastLeft != null && sbChk.breastRight != null)
                ? 0.5f * (sbChk.breastLeft.position + sbChk.breastRight.position)
                : Vector3.zero;
            Vector3 poolACenterW = ComputeBakedWorldCenter(cumCtrl.PoolARenderer);
            Vector3 poolBCenterW = ComputeBakedWorldCenter(cumCtrl.PoolBRenderer);
            float poolADistCm = Vector3.Distance(poolACenterW, bMidChk) * 100f;
            float poolBDistCm = Vector3.Distance(poolBCenterW, bMidChk) * 100f;
            float poolADyCm = (poolACenterW.y - bMidChk.y) * 100f;
            // Upper cleavage root sits ~3..13cm above breastMidY (strictly below neck!)
            bool poolUpperCleavageOk = sbChk == null || (!cumCtrl.IsBoundToPartner && poolADistCm <= 22f && poolBDistCm <= 22f && poolADyCm >= 2.0f && poolADyCm <= 14.0f);
            bool test7Pass = allVariantsOk && bone4Ok && poolUpperCleavageOk;
            Debug.Log($"CUM_EFFECT_TEST: Test7_UpperCleavageAndBone4={(test7Pass ? "PASS" : "FAIL")} variantsOk={allVariantsOk} bone4={bone4Ok} upperCleavage={poolUpperCleavageOk}(dA={poolADistCm:F1}cm,dB={poolBDistCm:F1}cm,dyA={poolADyCm:+0.0;-0.0}cm) activeShape={cumCtrl.ActiveVariantShape}");

            // Unlock sequence lock from Test 5 before testing scene switches in Tests 8..10!
            voiceCtrl.ResetDiagnosticsAndState(20261225);
            menuCtrl.SetSequenceControlLocked(false);

            // Test 8: Scene Switch Auto-Clear (Stay on Scene 2 -> switch to Scene 0 immediately clears to None!)
            bool wasStayBeforeSwitch = cumCtrl.Phase == PlayableCumEffectController.CumPhase.Stay && cumCtrl.PoolVisible;
            menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexKneel);
            cumCtrl.StepSimulation(dt);
            bool clearedOnSwitch = cumCtrl.Phase == PlayableCumEffectController.CumPhase.None && !cumCtrl.IsVisible && !cumCtrl.PoolVisible;
            bool test8Pass = wasStayBeforeSwitch && clearedOnSwitch;
            Debug.Log($"CUM_EFFECT_TEST: Test8_SceneSwitchAutoClear={(test8Pass ? "PASS" : "FAIL")} wasStay={wasStayBeforeSwitch} cleared={clearedOnSwitch} sceneIdx={menuCtrl.ActiveSceneIndex}");

            // Test 9: Scene 1 (Nipple) suppresses BOTH Jet and Pool completely!
            menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexNipple);
            cumCtrl.StepSimulation(dt);
            cumCtrl.TriggerCum();
            for (int f = 0; f < 25; f++) cumCtrl.StepSimulation(dt);
            bool test9Pass = cumCtrl.Phase == PlayableCumEffectController.CumPhase.None && !cumCtrl.IsVisible && !cumCtrl.JetVisible && !cumCtrl.PoolVisible;
            Debug.Log($"CUM_EFFECT_TEST: Test9_Scene1NippleSuppressed={(test9Pass ? "PASS" : "FAIL")} phase={cumCtrl.Phase} jetVis={cumCtrl.JetVisible} poolVis={cumCtrl.PoolVisible}");

            // Test 10: Scene 3 (AllFours) binds Pool to Partner's UPWARD-FACING FRONT sub-navel abdomen (strictly ABOVE hips/spine, NEVER underneath on bed!)
            GameObject tempPartner = null;
            bool test10Pass = false;
            float partnerBellyDistCm = 999f;
            float partnerPoolDyCm = -999f;
            try
            {
                GameObject pPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CumPartnerPrefabPath);
                if (pPrefab != null)
                {
                    tempPartner = (GameObject)PrefabUtility.InstantiatePrefab(pPrefab);
                    tempPartner.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    Animator pAnim = tempPartner.GetComponent<Animator>() ?? tempPartner.GetComponentInChildren<Animator>(true);
                    Transform pHips = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.Hips) : null;
                    Transform pSpine = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.Spine) : null;
                    Transform pFootL = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
                    Transform pToesL = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.LeftToes) : null;

                    // Exact SupinePartnerPlacementTool.cs L434-445 supine rotation (maps partner front natFwd -> world +Y upward!)
                    Vector3 natFwd = Vector3.forward;
                    if (pFootL != null && pToesL != null)
                    {
                        Vector3 ft = pToesL.position - pFootL.position;
                        ft.y = 0f;
                        if (ft.sqrMagnitude > 1e-6f) natFwd = ft.normalized;
                    }
                    float natYawDeg = Mathf.Atan2(natFwd.x, natFwd.z) * Mathf.Rad2Deg;
                    Quaternion supineRot = Quaternion.AngleAxis(180f, Vector3.up)
                        * Quaternion.AngleAxis(-90f, Vector3.right)
                        * Quaternion.AngleAxis(-natYawDeg, Vector3.up);
                    tempPartner.transform.SetPositionAndRotation(new Vector3(0.5f, 0.25f, 0.3f), supineRot);

                    menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexAllFours);
                    cumCtrl.StepSimulation(dt);
                    cumCtrl.TriggerCum();
                    for (int f = 0; f < 160; f++) cumCtrl.StepSimulation(dt);

                    Vector3 pPoolC = ComputeBakedWorldCenter(cumCtrl.PoolARenderer);
                    Vector3 expectedSubNavel = (pHips != null && pSpine != null)
                        ? Vector3.Lerp(pHips.position, pSpine.position, 0.50f)
                        : tempPartner.transform.position;
                    partnerBellyDistCm = Vector3.Distance(pPoolC, expectedSubNavel) * 100f;
                    partnerPoolDyCm = (pPoolC.y - expectedSubNavel.y) * 100f;
                    test10Pass = cumCtrl.IsBoundToPartner
                        && cumCtrl.PoolPhase == PlayableCumEffectController.CumPhase.Stay
                        && cumCtrl.PoolVisible
                        && partnerPoolDyCm >= 5.0f
                        && partnerBellyDistCm <= 18f;
                    Debug.Log($"CUM_EFFECT_TEST: Test10_Scene3PartnerSubNavel={(test10Pass ? "PASS" : "FAIL")} boundPartner={cumCtrl.IsBoundToPartner} natFwd={natFwd} poolC={pPoolC} subNavelBone={expectedSubNavel} dy={partnerPoolDyCm:+0.0;-0.0}cm dist={partnerBellyDistCm:F1}cm");
                }
            }
            finally
            {
                if (tempPartner != null) UnityEngine.Object.DestroyImmediate(tempPartner);
            }

            // Test 11: VR Controller Guide UI (Right Stick Click row) & Localization (ja.json partner_display + stick_click)
            UiLocalizationManager.Reload("ja");
            string locStickKey = UiLocalizationManager.Get("controller.right.menu_closed.stick_click_key", "");
            string locStickDesc = UiLocalizationManager.Get("controller.right.menu_closed.stick_click_desc", "");
            string locPartnerHdr = UiLocalizationManager.Get("advanced.partner_display.header", "");
            string locPartnerNorm = UiLocalizationManager.Get("advanced.partner_display.normal", "");
            string locPartnerTrans = UiLocalizationManager.Get("advanced.partner_display.translucent", "");
            string locPartnerHide = UiLocalizationManager.Get("advanced.partner_display.hidden", "");
            var guideUi = UnityEngine.Object.FindFirstObjectByType<VrControllerGuideUi>(FindObjectsInactive.Include);
            bool guideRowOk = false;
            if (guideUi != null)
            {
                guideUi.RefreshVisibilityAndText(force: true, vrActiveOverride: true);
                guideRowOk = guideUi.RightContainsKey(locStickKey);
            }
            bool test11Pass = !string.IsNullOrEmpty(locStickKey) && !string.IsNullOrEmpty(locStickDesc)
                && !string.IsNullOrEmpty(locPartnerHdr) && !string.IsNullOrEmpty(locPartnerNorm)
                && !string.IsNullOrEmpty(locPartnerTrans) && !string.IsNullOrEmpty(locPartnerHide)
                && (guideUi == null || guideRowOk);
            Debug.Log($"CUM_EFFECT_TEST: Test11_GuideAndLocalization={(test11Pass ? "PASS" : "FAIL")} stick='{locStickKey}:{locStickDesc}' guideHasRow={guideRowOk} partner='{locPartnerHdr}({locPartnerNorm}/{locPartnerTrans}/{locPartnerHide})'");

            // Test 12: Real-time GPU Plug Anti-Penetration Wrap & Elastic Stretch MaterialPropertyBlock uniforms
            menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexLap);
            cumCtrl.StepSimulation(dt);
            var gpzLive = UnityEngine.Object.FindFirstObjectByType<GPZOpenXRContactBridge>(FindObjectsInactive.Exclude);
            Transform origPlugTf = gpzLive != null ? gpzLive.worldPlugTransform : null;
            GameObject tempPlugTfGo = null;
            bool test12Pass = false;
            Vector4 plugPushMpb = Vector4.zero;
            float strokeBiasMpb = 0f;
            try
            {
                if (gpzLive != null)
                {
                    tempPlugTfGo = new GameObject("CumVerifyTempPlug");
                    Vector3 plugAnchor = bMidChk != Vector3.zero ? (bMidChk + Vector3.forward * 0.04f - Vector3.up * 0.05f) : new Vector3(0f, 0.80f, 0.10f);
                    tempPlugTfGo.transform.SetPositionAndRotation(plugAnchor, Quaternion.LookRotation(Vector3.up, Vector3.forward));
                    gpzLive.worldPlugTransform = tempPlugTfGo.transform;
                    gpzLive.ApplyGPZContactsToRenderer();

                    cumCtrl.TriggerCum();
                    for (int f = 0; f < 160; f++) cumCtrl.StepSimulation(dt);
                    // Simulate upward plug stroke (+1.5cm in 3 frames) to verify elastic axial stretch bias
                    for (int f = 0; f < 3; f++)
                    {
                        tempPlugTfGo.transform.position += Vector3.up * 0.005f;
                        gpzLive.ApplyGPZContactsToRenderer();
                        cumCtrl.StepSimulation(dt);
                    }

                    var chkMpb = new MaterialPropertyBlock();
                    if (cumCtrl.PoolARenderer != null) cumCtrl.PoolARenderer.GetPropertyBlock(chkMpb);
                    plugPushMpb = chkMpb.GetVector("_CumPlugPush");
                    strokeBiasMpb = chkMpb.GetVector("_CumPlugOutBias").w;
                    test12Pass = cumCtrl.LastPlugWrapActive
                        && cumCtrl.LastPlugWrapRadius >= 0.020f
                        && plugPushMpb.x > 0.5f
                        && strokeBiasMpb > 0.05f;
                }
            }
            finally
            {
                if (gpzLive != null)
                {
                    gpzLive.worldPlugTransform = origPlugTf;
                    gpzLive.ApplyGPZContactsToRenderer();
                }
                if (tempPlugTfGo != null) UnityEngine.Object.DestroyImmediate(tempPlugTfGo);
            }
            Debug.Log($"CUM_EFFECT_TEST: Test12_PlugWrapUniforms={(test12Pass ? "PASS" : "FAIL")} wrapActive={cumCtrl.LastPlugWrapActive} rad={cumCtrl.LastPlugWrapRadius * 1000f:F1}mm mpbPush={plugPushMpb} strokeBias={strokeBiasMpb:F2}");

            // Restore initial Scene 2 (Lap) & clean reset before exit
            menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexLap);
            cumCtrl.ResetImmediate();
            voiceCtrl.ResetDiagnosticsAndState(20261225);

            bool allPass = matOk && durOk && test2Pass && test3Pass && test4Pass && test5Pass && test6Pass && test7Pass && test8Pass && test9Pass && test10Pass && test11Pass && test12Pass;
            string resultJson = string.Format(
                CultureInfo.InvariantCulture,
                "RESULT_JSON:{{\"pass\":{0},\"exec_sec\":{1:F2},\"stay_sec\":{2:F2},\"clear_sec\":{3:F2},\"test1_asset\":{4},\"test2_single_spread\":{5},\"test3_stay_indefinite\":{6},\"test4_clear\":{7},\"test5_double\":{8},\"test6_retrigger_keep_pool\":{9},\"test7_upper_cleavage\":{10},\"test8_scene_switch_clear\":{11},\"test9_scene1_suppressed\":{12},\"test10_scene3_partner_top\":{13},\"test11_guide_l10n\":{14},\"test12_plug_wrap\":{15},\"jet_plug_err_mm\":{16},\"pool_dy_cm\":{17},\"partner_dy_cm\":{18},\"partner_dist_cm\":{19}}}",
                allPass ? "true" : "false",
                cumCtrl.ExecDurationSec,
                cumCtrl.StayDurationSec,
                cumCtrl.ClearDurationSec,
                (matOk && durOk) ? "true" : "false",
                test2Pass ? "true" : "false",
                test3Pass ? "true" : "false",
                test4Pass ? "true" : "false",
                test5Pass ? "true" : "false",
                test6Pass ? "true" : "false",
                test7Pass ? "true" : "false",
                test8Pass ? "true" : "false",
                test9Pass ? "true" : "false",
                test10Pass ? "true" : "false",
                test11Pass ? "true" : "false",
                test12Pass ? "true" : "false",
                jetToPlugErrMm.ToString("F2", CultureInfo.InvariantCulture),
                poolADyCm.ToString("F2", CultureInfo.InvariantCulture),
                partnerPoolDyCm.ToString("F2", CultureInfo.InvariantCulture),
                partnerBellyDistCm.ToString("F2", CultureInfo.InvariantCulture));
            Debug.Log(resultJson);

            if (!allPass)
                throw new InvalidOperationException("WireAndVerifyCumEffectBatch failed one or more tests.");
        }

        /// <summary>
        /// Diagnostic: inspects exact world coordinates, resolved bone paths, GPZ_Jet &amp; GPZ_Pool bounds,
        /// and GPU pixel visibility in MilltinaPlayableScene across Lap (startup) and Kneel scenes.
        /// </summary>
        public static void DiagnoseCumLiveSceneBatch()
        {
            var scene = EditorSceneManager.OpenScene(CumPlayableScenePath, OpenSceneMode.Single);
            var voiceCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableVoiceAndCountdownController>(FindObjectsInactive.Include);
            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var cumCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableCumEffectController>(FindObjectsInactive.Include);
            if (voiceCtrl == null || menuCtrl == null || cumCtrl == null)
                throw new InvalidOperationException("Missing controllers in MilltinaPlayableScene.");

            var gpz = UnityEngine.Object.FindFirstObjectByType<GPZOpenXRContactBridge>(FindObjectsInactive.Exclude);
            var sb = UnityEngine.Object.FindFirstObjectByType<SoftBodyBreastController>(FindObjectsInactive.Exclude);
            if (gpz != null) gpz.ApplyGPZContactsToRenderer();

            Debug.Log($"CUM_DIAG_TRANSFORM: voiceCtrlPos={voiceCtrl.transform.position} scale={voiceCtrl.transform.lossyScale} cumCtrlPos={cumCtrl.transform.position} scale={cumCtrl.transform.lossyScale}");
            if (sb != null)
            {
                Vector3 bMid = (sb.breastLeft != null && sb.breastRight != null) ? 0.5f * (sb.breastLeft.position + sb.breastRight.position) : Vector3.zero;
                Debug.Log($"CUM_DIAG_MILLTINA: root={sb.transform.name} pos={sb.transform.position} scale={sb.transform.lossyScale} chest={sb.chestBone?.position} bMid={bMid} bodySmr={FindMilltinaBodySmr(sb.gameObject)?.transform.localScale}");
                // Count all transforms named "Chest" under sb.transform
                var chests = new List<string>();
                foreach (Transform t in sb.transform.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "Chest")
                        chests.Add($"{GetHierarchyPath(t, sb.transform)}(active={t.gameObject.activeInHierarchy},pos={t.position})");
                }
                Debug.Log($"CUM_DIAG_CHESTS({chests.Count}): {string.Join(" | ", chests)}");
            }
            if (gpz != null)
            {
                bool hasPlugTf = gpz.worldPlugTransform != null;
                Debug.Log($"CUM_DIAG_PLUG: hasLive={gpz.HasLivePlugPose} base={gpz.LastPlugBaseWorld} tip={gpz.LastPlugTipWorld} axis={gpz.LastPlugAxisWorld} plugObj={(hasPlugTf ? gpz.worldPlugTransform.name : "NULL")} active={(hasPlugTf && gpz.worldPlugTransform.gameObject.activeInHierarchy)} mode={gpz.activeSocketMode}");
            }

            // Also sample Lap M1 (startup playable motion) to inspect kneeling/sitting coordinates!
            AnimationClip lapM1 = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Lap_001.anim");
            if (lapM1 != null && sb != null)
            {
                lapM1.SampleAnimation(sb.gameObject, 0.2f);
                Vector3 bMidLap = (sb.breastLeft != null && sb.breastRight != null) ? 0.5f * (sb.breastLeft.position + sb.breastRight.position) : Vector3.zero;
                Debug.Log($"CUM_DIAG_LAP_POSE: chest={sb.chestBone?.position} bMid={bMidLap} chestFwd={sb.chestBone?.forward} chestUp={sb.chestBone?.up}");
            }

            // Trigger cum and step to pulse 1 peak (t = 0.33s)
            cumCtrl.ResetTelemetryForTest();
            cumCtrl.TriggerCum();
            for (int f = 0; f < 20; f++) cumCtrl.StepSimulation(1f / 60f);

            var jetSmr = cumCtrl.JetRenderer;
            var poolASmr = cumCtrl.PoolARenderer;
            var poolBSmr = cumCtrl.PoolBRenderer;
            if (poolASmr != null && poolASmr.bones != null)
            {
                var bPaths = new List<string>();
                for (int i = 0; i < poolASmr.bones.Length; i++)
                    bPaths.Add($"{i}:{GetHierarchyPath(poolASmr.bones[i], sb != null ? sb.transform : null)}(pos={poolASmr.bones[i]?.position},scale={poolASmr.bones[i]?.lossyScale})");
                Debug.Log($"CUM_DIAG_POOL_BONES: {string.Join(" | ", bPaths)}");
            }

            // Bake live world bounds of Jet, PoolA, PoolB at t=0.33s
            LogBakedWorldBounds("Jet@0.33s", jetSmr);
            LogBakedWorldBounds("PoolA@0.33s", poolASmr);
            LogBakedWorldBounds("PoolB@0.33s", poolBSmr);
            Debug.Log($"CUM_DIAG_STATE@0.33s: phase={cumCtrl.Phase} t={cumCtrl.PhaseTimeSec:F2}s jetVis={cumCtrl.JetVisible} jetA={cumCtrl.LastJetAlpha:F2} jetPos={cumCtrl.LastJetWorldPos} jetFwd={cumCtrl.LastJetWorldForward} jetRetract={jetSmr?.GetBlendShapeWeight(0):F1} jetDroop={jetSmr?.GetBlendShapeWeight(1):F1} poolVis={cumCtrl.PoolVisible} poolA={cumCtrl.LastPoolAlpha:F2} poolADrip={cumCtrl.LastPoolADrip:F1}");

            // Step to Stay (t = 2.6s)
            for (int f = 0; f < 140; f++) cumCtrl.StepSimulation(1f / 60f);
            LogBakedWorldBounds("PoolA@Stay", poolASmr);
            LogBakedWorldBounds("PoolB@Stay", poolBSmr);
            Debug.Log($"CUM_DIAG_STATE@Stay: phase={cumCtrl.Phase} t={cumCtrl.PhaseTimeSec:F2}s jetVis={cumCtrl.JetVisible} poolVis={cumCtrl.PoolVisible} poolA={cumCtrl.LastPoolAlpha:F2} poolASeed={poolASmr?.GetBlendShapeWeight(0):F1} poolALess={poolASmr?.GetBlendShapeWeight(1):F1} poolADrip={poolASmr?.GetBlendShapeWeight(2):F1}");

            // Step to Stay end (t = 20s)
            for (int f = 0; f < 1200; f++) cumCtrl.StepSimulation(1f / 60f);
            LogBakedWorldBounds("PoolA@Stay20s", poolASmr);
            LogBakedWorldBounds("PoolB@Stay20s", poolBSmr);

            // Also log native GPZ_Milk.fbx local scales & BlendShape bounds
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(CumMilkFbxPath);
            if (fbx != null)
            {
                foreach (var smr in fbx.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    Debug.Log($"CUM_DIAG_FBX[{smr.name}]: localPos={smr.transform.localPosition} localScale={smr.transform.localScale} lossyScale={smr.transform.lossyScale} meshBounds={smr.sharedMesh?.bounds} bsCount={smr.sharedMesh?.blendShapeCount}");
                }
            }

            cumCtrl.ResetImmediate();
        }

        /// <summary>
        /// GPU Render Verification (run with -Graphics): renders Milltina's chest close-up in
        /// (1) Baseline None, (2) Exec@0.33s (Jet pulse 1 peak), (3) Stay (Pool_A/B on breasts), (4) Post-Clear
        /// and asserts non-zero GPU pixel diffs for BOTH GPZ_Jet and GPZ_Pool_A/B plus exact 0 diff after Clear.
        /// </summary>
        public static void VerifyCumEffectGpuBatch()
        {
            GameObject camGo = null;
            GameObject tempPlugGo = null;
            RenderTexture rt = null;
            Texture2D texBase = null, texJet = null, texPoolMid = null, texPool = null, texPlugBase = null, texPlugWrap = null, texClear = null;
            try
            {
                EditorSceneManager.OpenScene(CumPlayableScenePath, OpenSceneMode.Single);
                var cumCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableCumEffectController>(FindObjectsInactive.Include);
                var menuCtrlGpu = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var sb = UnityEngine.Object.FindFirstObjectByType<SoftBodyBreastController>(FindObjectsInactive.Exclude);
                var gpzGpu = UnityEngine.Object.FindFirstObjectByType<GPZOpenXRContactBridge>(FindObjectsInactive.Exclude);
                if (cumCtrl == null || sb == null)
                    throw new InvalidOperationException("Missing PlayableCumEffectController or SoftBodyBreastController.");
                if (menuCtrlGpu != null)
                    menuCtrlGpu.SelectScene(PlayableCumEffectController.SceneIndexLap);
                if (gpzGpu != null)
                    gpzGpu.ApplyGPZContactsToRenderer();

                Vector3 chestCenter = (sb.breastLeft != null && sb.breastRight != null)
                    ? 0.5f * (sb.breastLeft.position + sb.breastRight.position)
                    : (sb.chestBone != null ? sb.chestBone.position : new Vector3(0f, 0.84f, 0f));

                camGo = new GameObject("CumGpuVerifyCam");
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.12f, 0.14f, 0.18f, 1f);
                cam.fieldOfView = 38f;
                cam.nearClipPlane = 0.02f;
                cam.farClipPlane = 10f;
                // Position camera 0.55m in front of Milltina's breasts (+Z) looking directly at cleavage
                Vector3 fwd = sb.transform.forward;
                Vector3 up = Vector3.up;
                Vector3 camPos = chestCenter + fwd * 0.55f + up * 0.04f;
                cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation((chestCenter + fwd * 0.08f + up * 0.02f) - camPos, Vector3.up));
                Debug.Log($"CUM_GPU_CAM: camPos={camPos} camFwd={cam.transform.forward} chestFwd={sb.chestBone?.forward} rootFwd={sb.transform.forward}");

                const int W = 512, H = 512;
                rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
                rt.Create();
                cam.targetTexture = rt;

                Texture2D Capture()
                {
                    cam.Render();
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    Texture2D tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    tex.Apply();
                    RenderTexture.active = prev;
                    return tex;
                }

                // Warm up URP render pipeline + shaders before capturing baseline
                cumCtrl.ResetImmediate();
                cam.Render();
                cam.Render();

                int CountDiffPixels(Texture2D a, Texture2D b, out float meanLumaDiff)
                {
                    Color32[] pa = a.GetPixels32();
                    Color32[] pb = b.GetPixels32();
                    int diffCount = 0;
                    double lumaSum = 0;
                    for (int i = 0; i < pa.Length; i++)
                    {
                        int d = Mathf.Abs(pa[i].r - pb[i].r) + Mathf.Abs(pa[i].g - pb[i].g) + Mathf.Abs(pa[i].b - pb[i].b);
                        if (d > 18)
                        {
                            diffCount++;
                            lumaSum += d / 3.0;
                        }
                    }
                    meanLumaDiff = diffCount > 0 ? (float)(lumaSum / diffCount) : 0f;
                    return diffCount;
                }

                // 1. Baseline (None)
                texBase = Capture();

                // 2. Exec @ 0.33s (Pulse 1 peak -> Jet ONLY check by temporarily hiding pools during capture!)
                cumCtrl.TriggerCum();
                for (int f = 0; f < 20; f++) cumCtrl.StepSimulation(1f / 60f);
                bool poolAWas = cumCtrl.PoolARenderer != null && cumCtrl.PoolARenderer.enabled;
                bool poolBWas = cumCtrl.PoolBRenderer != null && cumCtrl.PoolBRenderer.enabled;
                if (cumCtrl.PoolARenderer != null) cumCtrl.PoolARenderer.enabled = false;
                if (cumCtrl.PoolBRenderer != null) cumCtrl.PoolBRenderer.enabled = false;
                Vector3 jetVP = cam.WorldToViewportPoint(cumCtrl.LastJetWorldPos);
                texJet = Capture();
                if (cumCtrl.PoolARenderer != null) cumCtrl.PoolARenderer.enabled = poolAWas;
                if (cumCtrl.PoolBRenderer != null) cumCtrl.PoolBRenderer.enabled = poolBWas;

                // 3a. Exec @ 0.55s (Mid-Spread progressive appearance check with Jet hidden)
                for (int f = 0; f < 13; f++) cumCtrl.StepSimulation(1f / 60f);
                bool jetMidWas = cumCtrl.JetRenderer != null && cumCtrl.JetRenderer.enabled;
                if (cumCtrl.JetRenderer != null) cumCtrl.JetRenderer.enabled = false;
                texPoolMid = Capture();
                if (cumCtrl.JetRenderer != null) cumCtrl.JetRenderer.enabled = jetMidWas;

                // 3b. Stay (Full Pools on breasts)
                for (int f = 0; f < 127; f++) cumCtrl.StepSimulation(1f / 60f);
                Vector3 poolAC = ComputeBakedWorldCenter(cumCtrl.PoolARenderer);
                Vector3 poolBC = ComputeBakedWorldCenter(cumCtrl.PoolBRenderer);
                Vector3 poolVP = cam.WorldToViewportPoint(poolAC);
                float poolDyCm = (poolAC.y - chestCenter.y) * 100f;
                texPool = Capture();

                // 3c. Plug Anti-Penetration Wrap GPU verification: place an opaque test cylinder intersecting poolAC!
                Transform origPlugTf = gpzGpu != null ? gpzGpu.worldPlugTransform : null;
                tempPlugGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                tempPlugGo.name = "CumGpuTempPlug";
                tempPlugGo.transform.SetPositionAndRotation(poolAC - Vector3.up * 0.06f + fwd * 0.002f, Quaternion.identity);
                tempPlugGo.transform.localScale = new Vector3(0.036f, 0.070f, 0.036f);
                // Measure baseline with cylinder visible & pools hidden
                if (cumCtrl.PoolARenderer != null) cumCtrl.PoolARenderer.enabled = false;
                if (cumCtrl.PoolBRenderer != null) cumCtrl.PoolBRenderer.enabled = false;
                texPlugBase = Capture();
                // Now orient a plug root transform along +Y right through poolAC so GPU wrap stretches the pool OVER the cylinder!
                GameObject plugAxisGo = new GameObject("CumGpuTempPlugAxis");
                plugAxisGo.transform.SetParent(tempPlugGo.transform, false);
                plugAxisGo.transform.position = poolAC - Vector3.up * 0.13f + fwd * 0.002f;
                plugAxisGo.transform.rotation = Quaternion.LookRotation(Vector3.up, fwd);
                if (gpzGpu != null)
                {
                    gpzGpu.worldPlugTransform = plugAxisGo.transform;
                    gpzGpu.ApplyGPZContactsToRenderer();
                }
                cumCtrl.StepSimulation(1f / 60f);
                texPlugWrap = Capture();
                if (gpzGpu != null)
                {
                    gpzGpu.worldPlugTransform = origPlugTf;
                    gpzGpu.ApplyGPZContactsToRenderer();
                }
                UnityEngine.Object.DestroyImmediate(tempPlugGo);
                tempPlugGo = null;

                // 4. Clear (Right Stick Click / R key -> 0.85s -> None)
                cumCtrl.TriggerClear();
                for (int f = 0; f < 55; f++) cumCtrl.StepSimulation(1f / 60f);
                texClear = Capture();

                int jetDiffPx = CountDiffPixels(texBase, texJet, out float jetLuma);
                int poolMidDiffPx = CountDiffPixels(texBase, texPoolMid, out _);
                int poolDiffPx = CountDiffPixels(texBase, texPool, out float poolLuma);
                int plugWrapDiffPx = CountDiffPixels(texPlugBase, texPlugWrap, out _);
                int clearDiffPx = CountDiffPixels(texBase, texClear, out _);
                int jetVsClear = CountDiffPixels(texClear, texJet, out _);
                int poolVsClear = CountDiffPixels(texClear, texPool, out _);

                bool pass = jetDiffPx >= 100
                    && poolMidDiffPx >= 20
                    && poolDiffPx > poolMidDiffPx
                    && poolDiffPx >= 200
                    && plugWrapDiffPx >= 200
                    && clearDiffPx <= 10
                    && poolDyCm >= 1f && poolDyCm <= 14f;
                Debug.Log($"CUM_GPU_VERIFY: {(pass ? "PASS" : "FAIL")} jetDiffPx={jetDiffPx}(vsClr={jetVsClear},luma={jetLuma:F1},vp={jetVP}) poolMidPx={poolMidDiffPx} poolFullPx={poolDiffPx}(vsClr={poolVsClear},luma={poolLuma:F1},vp={poolVP}) plugWrapPx={plugWrapDiffPx} clearDiffPx={clearDiffPx} poolACenter={poolAC} poolBCenter={poolBC} chestCenter={chestCenter} poolDy={poolDyCm:+0.0;-0.0}cm");
                Debug.Log(string.Format(
                    CultureInfo.InvariantCulture,
                    "RESULT_JSON:{{\"pass\":{0},\"jet_diff_px\":{1},\"pool_mid_diff_px\":{2},\"pool_diff_px\":{3},\"plug_wrap_diff_px\":{4},\"clear_diff_px\":{5},\"pool_dy_cm\":{6}}}",
                    pass ? "true" : "false", jetDiffPx, poolMidDiffPx, poolDiffPx, plugWrapDiffPx, clearDiffPx, poolDyCm.ToString("F2", CultureInfo.InvariantCulture)));

                if (!pass)
                    throw new InvalidOperationException("VerifyCumEffectGpuBatch failed visual render assertions.");
            }
            finally
            {
                if (tempPlugGo != null) UnityEngine.Object.DestroyImmediate(tempPlugGo);
                if (texBase != null) UnityEngine.Object.DestroyImmediate(texBase);
                if (texJet != null) UnityEngine.Object.DestroyImmediate(texJet);
                if (texPoolMid != null) UnityEngine.Object.DestroyImmediate(texPoolMid);
                if (texPool != null) UnityEngine.Object.DestroyImmediate(texPool);
                if (texPlugBase != null) UnityEngine.Object.DestroyImmediate(texPlugBase);
                if (texPlugWrap != null) UnityEngine.Object.DestroyImmediate(texPlugWrap);
                if (texClear != null) UnityEngine.Object.DestroyImmediate(texClear);
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static string GetHierarchyPath(Transform t, Transform stopAt)
        {
            if (t == null) return "NULL";
            var stack = new List<string>();
            Transform cur = t;
            while (cur != null && cur != stopAt)
            {
                stack.Add(cur.name);
                cur = cur.parent;
            }
            stack.Reverse();
            return string.Join("/", stack);
        }

        private static void LogBakedWorldBounds(string label, SkinnedMeshRenderer smr)
        {
            if (smr == null || smr.sharedMesh == null)
            {
                Debug.Log($"CUM_DIAG_BOUNDS[{label}]: NULL");
                return;
            }
            Mesh m = new Mesh();
            try
            {
                smr.BakeMesh(m, true);
                Vector3[] vs = m.vertices;
                if (vs == null || vs.Length == 0)
                {
                    Debug.Log($"CUM_DIAG_BOUNDS[{label}]: EMPTY");
                    return;
                }
                Matrix4x4 l2w = smr.transform.localToWorldMatrix;
                Bounds b = new Bounds(l2w.MultiplyPoint3x4(vs[0]), Vector3.zero);
                for (int i = 1; i < vs.Length; i++)
                    b.Encapsulate(l2w.MultiplyPoint3x4(vs[i]));
                Debug.Log($"CUM_DIAG_BOUNDS[{label}]: enabled={smr.enabled} smrPos={smr.transform.position} smrScale={smr.transform.lossyScale} center={b.center} size={b.size} min={b.min} max={b.max}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(m);
            }
        }

        private static Vector3 ComputeBakedWorldCenter(SkinnedMeshRenderer smr)
        {
            if (smr == null || smr.sharedMesh == null) return Vector3.zero;
            Mesh tmp = new Mesh();
            try
            {
                smr.BakeMesh(tmp, true);
                Vector3[] vs = tmp.vertices;
                if (vs == null || vs.Length == 0) return Vector3.zero;
                Matrix4x4 l2w = smr.transform.localToWorldMatrix;
                Bounds b = new Bounds(l2w.MultiplyPoint3x4(vs[0]), Vector3.zero);
                for (int i = 1; i < vs.Length; i++) b.Encapsulate(l2w.MultiplyPoint3x4(vs[i]));
                return b.center;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmp);
            }
        }

        private static SkinnedMeshRenderer FindNamedChildSmr(GameObject root, string targetName)
        {
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr != null && string.Equals(smr.name, targetName, StringComparison.OrdinalIgnoreCase))
                    return smr;
            }
            return null;
        }

        private static SkinnedMeshRenderer FindMilltinaBodySmr(GameObject root)
        {
            SkinnedMeshRenderer fallback = null;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.sharedMesh == null) continue;
                if (string.Equals(smr.name, "Milltina_body", StringComparison.OrdinalIgnoreCase))
                    return smr;
                if (fallback == null || smr.sharedMesh.vertexCount > fallback.sharedMesh.vertexCount)
                    fallback = smr;
            }
            return fallback;
        }

        private static Vector3 ComputeCombinedBoundsCenter(SkinnedMeshRenderer a, SkinnedMeshRenderer b)
        {
            Bounds combined = new Bounds();
            bool hasAny = false;
            SkinnedMeshRenderer[] list = { a, b };
            foreach (var smr in list)
            {
                if (smr == null || smr.sharedMesh == null) continue;
                Mesh tmp = new Mesh();
                try
                {
                    smr.BakeMesh(tmp, true);
                    Matrix4x4 l2w = smr.transform.localToWorldMatrix;
                    foreach (Vector3 v in tmp.vertices)
                    {
                        Vector3 w = l2w.MultiplyPoint3x4(v);
                        if (!hasAny) { combined = new Bounds(w, Vector3.zero); hasAny = true; }
                        else combined.Encapsulate(w);
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tmp);
                }
            }
            return combined.center;
        }

        private static int FindNearestVertexIndex(Vector3 pointW, Vector3[] vertsW, List<int> candidateIndices)
        {
            int best = candidateIndices[0];
            float bestSqr = float.MaxValue;
            for (int k = 0; k < candidateIndices.Count; k++)
            {
                int idx = candidateIndices[k];
                float d = (vertsW[idx] - pointW).sqrMagnitude;
                if (d < bestSqr)
                {
                    bestSqr = d;
                    best = idx;
                }
            }
            return best;
        }

        private static void SaveOrReplaceMeshAsset(Mesh mesh, string assetPath)
        {
            if (AssetDatabase.LoadAssetAtPath<Mesh>(assetPath) != null)
                AssetDatabase.DeleteAsset(assetPath);
            AssetDatabase.CreateAsset(mesh, assetPath);
            AssetDatabase.SaveAssets();
        }
    }
}
#endif
