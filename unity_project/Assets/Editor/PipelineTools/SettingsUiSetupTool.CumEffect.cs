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
                    profile = BuildOrUpdateCumAnimProfile(milkMat, jetMesh, variantPools);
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
            Shader sh = Shader.Find("Hidden/lilToonTransparent") ?? Shader.Find("lilToon");
            if (sh == null || sh.name.Contains("Error"))
                throw new InvalidOperationException("lilToonTransparent shader not found for GPZ_Milk.mat.");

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

            // Faithful GPZ_Milk.mat properties for URP Hidden/lilToonTransparent
            mat.SetColor("_Color", new Color(0.9622641f, 0.9420682f, 0.9350303f, 0.9019608f));
            mat.SetFloat("_TransparentMode", 0f);
            mat.SetFloat("_Cull", 0f);
            mat.SetFloat("_ZWrite", 1f);
            mat.SetFloat("_SrcBlend", 1f);
            mat.SetFloat("_DstBlend", 10f);
            mat.SetFloat("_SrcBlendAlpha", 1f);
            mat.SetFloat("_DstBlendAlpha", 10f);
            mat.SetFloat("_SrcBlendFA", 1f);
            mat.SetFloat("_DstBlendFA", 1f);
            mat.SetFloat("_AlphaBoostFA", 10f);
            mat.SetFloat("_Smoothness", 1.0f);

            // Glossy MatCap highlight
            mat.SetFloat("_UseMatCap", 1f);
            mat.SetTexture("_MatCapTex", matCap);
            mat.SetColor("_MatCapColor", new Color(0.9245283f, 0.7084629f, 0.63234246f, 1f));
            mat.SetFloat("_MatCapBlend", 1f);
            mat.SetFloat("_MatCapBlendMode", 1f);
            mat.SetFloat("_MatCapApplyTransparency", 1f);
            mat.SetFloat("_MatCapEnableLighting", 1f);
            mat.SetFloat("_MatCapNormalStrength", 1f);
            mat.SetFloat("_MatCapPerspective", 1f);
            mat.SetFloat("_MatCapVRParallaxStrength", 1f);
            mat.SetFloat("_MatCapZRotCancel", 1f);
            mat.SetFloat("_UseMatCap2nd", 0f);

            // Rim & RimShade (wet translucent edge gloss)
            mat.SetFloat("_UseRim", 1f);
            mat.SetColor("_RimColor", Color.white);
            mat.SetFloat("_RimBorder", 0.367f);
            mat.SetFloat("_RimBlur", 0.075f);
            mat.SetFloat("_RimFresnelPower", 5.5f);
            mat.SetFloat("_RimApplyTransparency", 1f);
            mat.SetFloat("_RimEnableLighting", 1f);
            mat.SetFloat("_RimBackfaceMask", 1f);
            mat.SetFloat("_RimShadowMask", 1f);
            mat.SetFloat("_UseRimShade", 1f);
            mat.SetColor("_RimShadeColor", new Color(0.75686276f, 0.69803923f, 0.72874284f, 1f));
            mat.SetFloat("_RimShadeBorder", 0.619f);
            mat.SetFloat("_RimShadeBlur", 0.434f);

            // Soft milky shading
            mat.SetFloat("_ShadowStrength", 1f);
            mat.SetColor("_ShadowColor", new Color(1f, 0.9717621f, 0.96415085f, 1f));
            mat.SetFloat("_ShadowBorder", 1f);
            mat.SetFloat("_ShadowBlur", 1f);
            mat.SetFloat("_ShadowBorderRange", 0.27f);
            mat.SetColor("_Shadow2ndColor", new Color(0.9169811f, 0.84258455f, 0.89259034f, 0.711f));
            mat.SetFloat("_Shadow2ndBorder", 0.651f);
            mat.SetFloat("_Shadow2ndBlur", 0.274f);
            mat.SetColor("_Shadow3rdColor", new Color(0.7584905f, 0.6969524f, 0.7462857f, 1f));
            mat.SetFloat("_Shadow3rdBorder", 0.262f);
            mat.SetFloat("_Shadow3rdBlur", 0.103f);
            mat.SetFloat("_ShadowReceive", 0f);
            mat.SetFloat("_Shadow2ndReceive", 0f);
            mat.SetFloat("_Shadow3rdReceive", 0f);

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

                    // Compute exact cleavage-front target center directly from Milltina's Breast_L / Breast_R bones
                    Vector3 breastMidW = (sb.breastLeft != null && sb.breastRight != null)
                        ? 0.5f * (sb.breastLeft.position + sb.breastRight.position)
                        : socketWorld;
                    Vector3 cleavageAimW = new Vector3(breastMidW.x, breastMidW.y + 0.015f, Mathf.Max(socketWorld.z, breastMidW.z + 0.06f));

                    // Place GPZ_Milk initially at origin with chestScale, then align pool centroid directly onto Milltina's cleavage!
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

                    // Restrict candidate body vertices strictly to breast/chest front region (excludes Neck/Head!)
                    var bodyRegionIndices = new List<int>(4096);
                    float maxChestY = breastMidW.y + 0.14f;
                    float minChestY = breastMidW.y - 0.14f;
                    Bounds chestRegion = new Bounds(new Vector3(breastMidW.x, breastMidW.y, breastMidW.z + 0.06f), new Vector3(0.34f, 0.28f, 0.28f));
                    for (int i = 0; i < bodyWorldVerts.Length; i++)
                    {
                        Vector3 bw = bodyWorldVerts[i];
                        if (bw.y >= minChestY && bw.y <= maxChestY && chestRegion.Contains(bw))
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

                    // Align GPZ_Pool_A/B centroid in ALL 3 axes directly onto Milltina's cleavage front surface!
                    Vector3 poolCenterW = ComputeCombinedBoundsCenter(poolASmr, poolBSmr);
                    int nearestCenterIdx = FindNearestVertexIndex(cleavageAimW, bodyWorldVerts, bodyRegionIndices);
                    Vector3 targetFrontW = bodyWorldVerts[nearestCenterIdx];
                    Vector3 fullShift = new Vector3(breastMidW.x - poolCenterW.x, targetFrontW.y - poolCenterW.y, targetFrontW.z - poolCenterW.z);
                    milkInst.transform.position += fullShift;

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
            for (int sm = 0; sm < srcMesh.subMeshCount; sm++)
                outMesh.SetTriangles(srcMesh.GetTriangles(sm), sm);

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

            outMesh.boneWeights = dstWeights;
            outMesh.bindposes = bindposes;
            outMesh.RecalculateBounds();

            SaveOrReplaceMeshAsset(outMesh, assetPath);
            return AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
        }

        private static GPZCumAnimationProfile BuildOrUpdateCumAnimProfile(
            Material milkMat,
            Mesh jetMesh,
            GPZCumAnimationProfile.VariantPoolSet[] variantPools)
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
            prof.execPhase = ExtractPhaseCurves(execClip);
            prof.stayPhase = ExtractPhaseCurves(stayClip);
            prof.clearPhase = ExtractPhaseCurves(clearClip);

            EditorUtility.SetDirty(prof);
            AssetDatabase.SaveAssets();
            Debug.Log($"CUM_EFFECT_PROFILE: Saved {CumAnimProfilePath} Exec={prof.execPhase.durationSec:F2}s Stay={prof.stayPhase.durationSec:F2}s Clear={prof.clearPhase.durationSec:F2}s Variants={prof.variantPools.Length}");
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

            // Test 1: Asset & Material completeness gate
            bool hasMatCap = profile != null && profile.milkMaterial != null && profile.milkMaterial.GetTexture("_MatCapTex") != null;
            bool matOk = profile != null
                && profile.IsComplete
                && profile.milkMaterial != null
                && profile.milkMaterial.shader != null
                && !profile.milkMaterial.shader.name.Contains("Error")
                && hasMatCap;
            bool durOk = Mathf.Abs(cumCtrl.ExecDurationSec - 2.42f) < 0.05f
                && Mathf.Abs(cumCtrl.StayDurationSec - 20.0f) < 0.1f
                && Mathf.Abs(cumCtrl.ClearDurationSec - 0.8f) < 0.05f;
            Debug.Log($"CUM_EFFECT_TEST: Test1_AssetGate={(matOk && durOk ? "PASS" : "FAIL")} isComp={(profile?.IsComplete ?? false)} ctrlHas={cumCtrl.HasCompleteAssets} jet={(profile?.jetMesh != null)} matCap={hasMatCap} shader={(profile?.milkMaterial?.shader?.name ?? "NULL")} exec={cumCtrl.ExecDurationSec:F2}s stay={cumCtrl.StayDurationSec:F2}s clear={cumCtrl.ClearDurationSec:F2}s variants={(profile?.variantPools?.Length ?? 0)}");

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

            // Step through 2.42s Exec and measure peak jet alpha & plug-tip alignment
            float maxJetAlphaSingle = 0f;
            float maxPoolAlphaExec = 0f;
            float jetToPlugErrMm = 0f;
            bool measuredJetAlign = false;
            for (int f = 0; f < 150; f++)
            {
                voiceCtrl.StepSimulation(dt, virtualPlayback: true);
                cumCtrl.StepSimulation(dt);
                if (cumCtrl.Phase == PlayableCumEffectController.CumPhase.Exec)
                {
                    maxJetAlphaSingle = Mathf.Max(maxJetAlphaSingle, cumCtrl.LastJetAlpha);
                    maxPoolAlphaExec = Mathf.Max(maxPoolAlphaExec, cumCtrl.LastPoolAlpha);
                    if (!measuredJetAlign && cumCtrl.JetVisible && gpz != null && gpz.HasLivePlugPose)
                    {
                        jetToPlugErrMm = Vector3.Distance(cumCtrl.LastJetWorldPos, gpz.LastPlugTipWorld) * 1000f;
                        measuredJetAlign = true;
                    }
                }
            }
            bool test2Pass = singleTriggered && beforeZeroHidden && singleEnteredExec
                && maxJetAlphaSingle > 0.5f && maxPoolAlphaExec > 0.5f
                && cumCtrl.Phase == PlayableCumEffectController.CumPhase.Stay
                && !cumCtrl.JetVisible && cumCtrl.PoolVisible
                && (!measuredJetAlign || jetToPlugErrMm <= 15f);
            Debug.Log($"CUM_EFFECT_TEST: Test2_SinglePressExec={(test2Pass ? "PASS" : "FAIL")} before0Hidden={beforeZeroHidden} maxJetA={maxJetAlphaSingle:F2} maxPoolA={maxPoolAlphaExec:F2} jetPlugErr={jetToPlugErrMm:F1}mm postPhase={cumCtrl.Phase}");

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

            // Test 6: Re-Trigger during Stay restarts Exec cleanly
            int prevTrigCount = cumCtrl.TriggerCount;
            cumCtrl.TriggerCum();
            bool reTrigOk = cumCtrl.Phase == PlayableCumEffectController.CumPhase.Exec
                && cumCtrl.PhaseTimeSec < 0.02f
                && cumCtrl.TriggerCount == prevTrigCount + 1
                && cumCtrl.JetVisible;
            // Advance back to Stay for Test 7
            for (int f = 0; f < 155; f++) cumCtrl.StepSimulation(dt);
            bool test6Pass = reTrigOk && cumCtrl.Phase == PlayableCumEffectController.CumPhase.Stay;
            Debug.Log($"CUM_EFFECT_TEST: Test6_RetriggerDuringStay={(test6Pass ? "PASS" : "FAIL")} reTrigExec={reTrigOk} backToStay={(cumCtrl.Phase == PlayableCumEffectController.CumPhase.Stay)}");

            // Test 7: All 3 body variants have valid Bone4 pools and non-zero bones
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
            bool test7Pass = allVariantsOk && bone4Ok;
            Debug.Log($"CUM_EFFECT_TEST: Test7_ThreeVariantsAndBone4={(test7Pass ? "PASS" : "FAIL")} variantsOk={allVariantsOk} bone4={bone4Ok} activeShape={cumCtrl.ActiveVariantShape}");

            // Clean reset before exit
            cumCtrl.ResetImmediate();
            voiceCtrl.ResetDiagnosticsAndState(20261225);

            bool allPass = matOk && durOk && test2Pass && test3Pass && test4Pass && test5Pass && test6Pass && test7Pass;
            string resultJson = string.Format(
                CultureInfo.InvariantCulture,
                "RESULT_JSON:{{\"pass\":{0},\"exec_sec\":{1:F2},\"stay_sec\":{2:F2},\"clear_sec\":{3:F2},\"test1_asset\":{4},\"test2_single\":{5},\"test3_stay_indefinite\":{6},\"test4_clear\":{7},\"test5_double\":{8},\"test6_retrigger\":{9},\"test7_variants_bone4\":{10},\"jet_plug_err_mm\":{11}}}",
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
                jetToPlugErrMm.ToString("F2", CultureInfo.InvariantCulture));
            Debug.Log(resultJson);

            if (!allPass)
                throw new InvalidOperationException("WireAndVerifyCumEffectBatch failed one or more tests.");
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
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, assetPath);
            }
            AssetDatabase.SaveAssets();
        }
    }
}
#endif
