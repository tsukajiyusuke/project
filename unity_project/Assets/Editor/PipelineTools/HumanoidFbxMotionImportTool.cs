using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using VRGame.SoftBody;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Reusable, parameterized Unity Editor tool for importing retargeted FBX motion files
    /// (e.g. Kimodo + Blender retargeted FBX) into standalone Unity Humanoid AnimationClip (.anim)
    /// assets and verifying material, avatar, bone range, grounding, and mesh-motion diagnostics
    /// on a target character variant before preview recording.
    /// </summary>
    public static class HumanoidFbxMotionImportTool
    {
        private const string DefaultScenePath = "Assets/Scenes/MilltinaMotionTest.unity";

        public static void ImportFbxToHumanoidAnimBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string fbxSourceArg = GetArg(args, "-fbxSource", "");
                if (string.IsNullOrWhiteSpace(fbxSourceArg))
                    throw new ArgumentException("Missing required argument: -fbxSource <path>");

                string fbxSourceAbs = Path.IsPathRooted(fbxSourceArg)
                    ? fbxSourceArg
                    : Path.GetFullPath(Path.Combine(projectRoot, fbxSourceArg));
                if (!File.Exists(fbxSourceAbs))
                    throw new FileNotFoundException($"Source FBX not found: {fbxSourceAbs}");

                string outputFolder = GetArg(args, "-outputFolder", "Assets/GameCharacters/Common/Motions/Kimodo_Imported");
                string clipName = GetArg(args, "-clipName", Path.GetFileNameWithoutExtension(fbxSourceAbs));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                bool loopTime = !string.Equals(GetArg(args, "-loopTime", "true"), "false", StringComparison.OrdinalIgnoreCase);
                bool keepFbxCopy = string.Equals(GetArg(args, "-keepFbxCopy", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string avatarSetupMode = GetArg(args, "-avatarSetup", "CreateFromThisModel");

                ImportFbxToHumanoidAnim(fbxSourceAbs, outputFolder, clipName, scenePath, variantIndex, loopTime, keepFbxCopy, avatarSetupMode);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("FBX_IMPORT_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        public static void ImportFbxToHumanoidAnim(
            string fbxSourceAbs,
            string outputFolder,
            string clipName,
            string scenePath,
            int variantIndex,
            bool loopTime,
            bool keepFbxCopy,
            string avatarSetupMode = "CreateFromThisModel")
        {
            EnsureAssetFolder(outputFolder);

            // Open scene and locate target character variant + Humanoid Avatar
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
                throw new InvalidOperationException($"Failed to open scene: {scenePath}");

            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            GameObject charGo = null;
            if (harness != null)
            {
                harness.PrepareDeterministicDemo();
                int safeIdx = Mathf.Clamp(variantIndex, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
                harness.SelectVariant(safeIdx);
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                if (harness.variantInstances != null && harness.variantInstances.Length > safeIdx)
                    charGo = harness.variantInstances[safeIdx];
            }

            var animator = charGo != null
                ? charGo.GetComponentInChildren<Animator>(true)
                : UnityEngine.Object.FindFirstObjectByType<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
                throw new InvalidOperationException("Target character does not have a valid Humanoid Avatar.");
            if (charGo == null) charGo = animator.gameObject;

            // Material & texture completeness gate on target character
            var smrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            if (smrs.Length == 0)
                throw new InvalidOperationException("No active SkinnedMeshRenderer found on target character.");

            int totalMats = 0, matsWithTex = 0, errShaders = 0;
            SkinnedMeshRenderer bodySmr = null;
            var seenMats = new HashSet<Material>();
            foreach (var s in smrs)
            {
                if (s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0) bodySmr = s;
                foreach (var m in s.sharedMaterials)
                {
                    if (m == null || !seenMats.Add(m)) continue;
                    totalMats++;
                    if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errShaders++;
                    if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                        (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                        matsWithTex++;
                }
            }
            if (bodySmr == null) bodySmr = smrs[0];
            if (errShaders > 0 || matsWithTex < totalMats)
                throw new InvalidOperationException($"Material/Texture gate failed: MatsWithTex={matsWithTex}/{totalMats}, ErrShaders={errShaders}");

            string tempFbxAssetPath = $"{outputFolder}/__tmp_import_{clipName}.fbx";
            string tempFbxAbs = Path.GetFullPath(Path.Combine(Application.dataPath, "..", tempFbxAssetPath));
            string outAnimAssetPath = $"{outputFolder}/{clipName}.anim";
            bool preferCopy = string.Equals(avatarSetupMode, "CopyFromOther", StringComparison.OrdinalIgnoreCase);
            string avatarSetupUsed = preferCopy ? "CopyFromOther" : "CreateFromThisModel";

            try
            {
                File.Copy(fbxSourceAbs, tempFbxAbs, true);
                AssetDatabase.ImportAsset(tempFbxAssetPath, ImportAssetOptions.ForceSynchronousImport);

                var importer = AssetImporter.GetAtPath(tempFbxAssetPath) as ModelImporter;
                if (importer == null)
                    throw new InvalidOperationException($"Failed to get ModelImporter for {tempFbxAssetPath}");

                ConfigureHumanoidImporter(importer, preferCopy ? animator.avatar : null, useCopyFromOther: preferCopy, loopTime: loopTime);
                AnimationClip srcClip = LoadPrimaryAnimationClip(tempFbxAssetPath);

                if (srcClip == null || !srcClip.isHumanMotion)
                {
                    bool fallbackCopy = !preferCopy;
                    avatarSetupUsed = fallbackCopy ? "CopyFromOther" : "CreateFromThisModel";
                    Debug.Log($"FBX_IMPORT_DIAG: Primary avatar setup did not yield a Humanoid clip; retrying with {avatarSetupUsed}.");
                    ConfigureHumanoidImporter(importer, fallbackCopy ? animator.avatar : null, useCopyFromOther: fallbackCopy, loopTime: loopTime);
                    srcClip = LoadPrimaryAnimationClip(tempFbxAssetPath);
                }

                if (srcClip == null)
                    throw new InvalidOperationException($"No AnimationClip found inside imported FBX: {fbxSourceAbs}");
                if (!srcClip.isHumanMotion)
                    throw new InvalidOperationException($"Imported AnimationClip '{srcClip.name}' is not a Humanoid clip (isHumanMotion=false).");

                // Clone into standalone .anim asset
                var outClip = UnityEngine.Object.Instantiate(srcClip);
                outClip.name = clipName;
                var settings = AnimationUtility.GetAnimationClipSettings(outClip);
                settings.loopTime = loopTime;
                settings.keepOriginalOrientation = true;
                settings.keepOriginalPositionY = true;
                settings.keepOriginalPositionXZ = true;
                settings.heightFromFeet = false;
                settings.level = 0f;
                AnimationUtility.SetAnimationClipSettings(outClip, settings);

                if (AssetDatabase.LoadAssetAtPath<AnimationClip>(outAnimAssetPath) != null)
                    AssetDatabase.DeleteAsset(outAnimAssetPath);
                AssetDatabase.CreateAsset(outClip, outAnimAssetPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                var savedClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(outAnimAssetPath);
                if (savedClip == null || !savedClip.isHumanMotion)
                    throw new InvalidOperationException($"Saved clip failed Humanoid check: {outAnimAssetPath}");

                // Quantitative PlayableGraph verification on target character variant
                RunHumanoidClipDiagnostics(charGo, animator, bodySmr, savedClip, avatarSetupUsed, matsWithTex, totalMats, errShaders, outAnimAssetPath);
            }
            finally
            {
                if (!keepFbxCopy)
                {
                    if (AssetDatabase.LoadMainAssetAtPath(tempFbxAssetPath) != null || File.Exists(tempFbxAbs))
                    {
                        AssetDatabase.DeleteAsset(tempFbxAssetPath);
                    }
                    bool deletedRawFile = false;
                    if (File.Exists(tempFbxAbs))
                    {
                        File.Delete(tempFbxAbs);
                        deletedRawFile = true;
                    }
                    string tempFbxMetaAbs = tempFbxAbs + ".meta";
                    if (File.Exists(tempFbxMetaAbs))
                    {
                        File.Delete(tempFbxMetaAbs);
                        deletedRawFile = true;
                    }
                    if (deletedRawFile)
                    {
                        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    }
                    AssetDatabase.SaveAssets();
                }
            }
        }

        private static void ConfigureHumanoidImporter(ModelImporter importer, Avatar sourceAvatar, bool useCopyFromOther, bool loopTime)
        {
            importer.importAnimation = true;
            importer.importBlendShapes = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.animationType = ModelImporterAnimationType.Human;
            if (useCopyFromOther && sourceAvatar != null)
            {
                importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                importer.sourceAvatar = sourceAvatar;
            }
            else
            {
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.sourceAvatar = null;
            }

            var defaultClips = importer.defaultClipAnimations;
            if (defaultClips != null && defaultClips.Length > 0)
            {
                var clips = new ModelImporterClipAnimation[defaultClips.Length];
                for (int i = 0; i < defaultClips.Length; i++)
                {
                    clips[i] = defaultClips[i];
                    clips[i].loopTime = loopTime;
                    clips[i].keepOriginalOrientation = true;
                    clips[i].keepOriginalPositionY = true;
                    clips[i].keepOriginalPositionXZ = true;
                    clips[i].lockRootRotation = true;
                    clips[i].lockRootHeightY = true;
                    clips[i].lockRootPositionXZ = true;
                    clips[i].heightFromFeet = false;
                }
                importer.clipAnimations = clips;
            }

            importer.SaveAndReimport();
        }

        private static AnimationClip LoadPrimaryAnimationClip(string fbxAssetPath)
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(fbxAssetPath);
            AnimationClip best = null;
            foreach (var obj in assets)
            {
                if (obj is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase))
                {
                    if (best == null || clip.length > best.length)
                        best = clip;
                }
            }
            return best;
        }

        private static void RunHumanoidClipDiagnostics(
            GameObject charGo,
            Animator animator,
            SkinnedMeshRenderer bodySmr,
            AnimationClip clip,
            string avatarSetupUsed,
            int matsWithTex,
            int totalMats,
            int errShaders,
            string outAnimAssetPath)
        {
            bool prevEnabled = animator.enabled;
            bool prevRootMotion = animator.applyRootMotion;
            AnimatorCullingMode prevCulling = animator.cullingMode;
            bool prevForce = bodySmr.forceMatrixRecalculationPerRender;
            bool prevOffscreen = bodySmr.updateWhenOffscreen;

            animator.enabled = true;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            bodySmr.forceMatrixRecalculationPerRender = true;
            bodySmr.updateWhenOffscreen = true;

            var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
            if (ctrl != null)
            {
                ctrl.EnsurePreset();
                ctrl.ApplyBodyShape();
                ctrl.SyncSpringBoneFromPreset();
            }

            PlayableGraph graph = PlayableGraph.Create("FbxImportDiagGraph");
            var tmpMesh0 = new Mesh();
            var tmpMeshSample = new Mesh();
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var playable = AnimationClipPlayable.Create(graph, clip);
                var output = AnimationPlayableOutput.Create(graph, "Anim", animator);
                output.SetSourcePlayable(playable);
                graph.Play();

                int sampleCount = Mathf.Max(16, Mathf.Min(60, Mathf.RoundToInt(clip.length * clip.frameRate / 4f)));
                float hipsMinY = float.PositiveInfinity, hipsMaxY = float.NegativeInfinity;
                float hipsMinZ = float.PositiveInfinity, hipsMaxZ = float.NegativeInfinity;
                float minFootY = float.PositiveInfinity;
                float minKneeY = float.PositiveInfinity;
                float minHandY = float.PositiveInfinity;
                float headMinY = float.PositiveInfinity, headMaxY = float.NegativeInfinity;
                float maxVertDelta = 0f;
                int nanCount = 0;

                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
                Transform lFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                Transform lKnee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform rKnee = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                Transform lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);

                Vector3[] baseVerts = null;

                for (int i = 0; i <= sampleCount; i++)
                {
                    float t = clip.length * ((float)i / sampleCount);
                    playable.SetTime(t);
                    graph.Evaluate(0f);

                    if (hips != null)
                    {
                        Vector3 p = hips.position;
                        if (HasNaN(p)) nanCount++;
                        hipsMinY = Mathf.Min(hipsMinY, p.y);
                        hipsMaxY = Mathf.Max(hipsMaxY, p.y);
                        hipsMinZ = Mathf.Min(hipsMinZ, p.z);
                        hipsMaxZ = Mathf.Max(hipsMaxZ, p.z);
                    }
                    if (head != null)
                    {
                        if (HasNaN(head.position)) nanCount++;
                        headMinY = Mathf.Min(headMinY, head.position.y);
                        headMaxY = Mathf.Max(headMaxY, head.position.y);
                    }
                    if (lFoot != null) minFootY = Mathf.Min(minFootY, lFoot.position.y);
                    if (rFoot != null) minFootY = Mathf.Min(minFootY, rFoot.position.y);
                    if (lKnee != null) minKneeY = Mathf.Min(minKneeY, lKnee.position.y);
                    if (rKnee != null) minKneeY = Mathf.Min(minKneeY, rKnee.position.y);
                    if (lHand != null) minHandY = Mathf.Min(minHandY, lHand.position.y);
                    if (rHand != null) minHandY = Mathf.Min(minHandY, rHand.position.y);

                    if (i == 0)
                    {
                        bodySmr.BakeMesh(tmpMesh0, true);
                        baseVerts = tmpMesh0.vertices;
                    }
                    else if (baseVerts != null && (i % 4 == 0))
                    {
                        bodySmr.BakeMesh(tmpMeshSample, true);
                        var verts = tmpMeshSample.vertices;
                        int n = Mathf.Min(baseVerts.Length, verts.Length);
                        for (int v = 0; v < n; v += 8)
                        {
                            float d = (verts[v] - baseVerts[v]).magnitude;
                            if (d > maxVertDelta) maxVertDelta = d;
                        }
                    }
                }

                int totalFrames = Mathf.RoundToInt(clip.length * clip.frameRate);
                float hipsZSpan = hipsMaxZ - hipsMinZ;
                float hipsYSpan = hipsMaxY - hipsMinY;

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "FBX_IMPORT_DIAG: Character={0} Clip={1} AvatarSetup={2} IsHuman={3} Frames={4} FPS={5:F1} Dur={6:F3}s Mats={7}/{8} ErrShaders={9} HipsY=[{10:F4},{11:F4}](span={12:F4}) HipsZ=[{13:F4},{14:F4}](span={15:F4}) HeadY=[{16:F4},{17:F4}] MinFootY={18:F4} MinKneeY={19:F4} MinHandY={20:F4} MaxVertDelta={21:F4}m NaNs={22}",
                    charGo.name, outAnimAssetPath, avatarSetupUsed, clip.isHumanMotion, totalFrames, clip.frameRate, clip.length,
                    matsWithTex, totalMats, errShaders,
                    hipsMinY, hipsMaxY, hipsYSpan, hipsMinZ, hipsMaxZ, hipsZSpan,
                    headMinY, headMaxY, minFootY, minKneeY, minHandY, maxVertDelta, nanCount));

                if (nanCount > 0)
                    throw new InvalidOperationException($"NaN bone positions detected ({nanCount}).");
                if (maxVertDelta < 0.005f)
                    throw new InvalidOperationException($"Motion appears frozen (MaxVertDelta={maxVertDelta:F5}m < 0.005m).");

                string maxDeltaStr = maxVertDelta.ToString("F4", CultureInfo.InvariantCulture);
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RESULT_JSON:{{\"status\":\"ok\",\"clip_path\":\"{0}\",\"character\":\"{1}\",\"avatar_setup\":\"{2}\",\"is_human\":{3},\"frames\":{4},\"fps\":{5:F1},\"duration_sec\":{6:F3},\"mats_with_tex\":{7},\"mats_total\":{8},\"err_shaders\":{9},\"hips_y_min\":{10:F4},\"hips_y_max\":{11:F4},\"hips_z_span\":{12:F4},\"min_foot_y\":{13:F4},\"min_knee_y\":{14:F4},\"min_hand_y\":{15:F4},\"max_vert_delta_m\":{16}}}",
                    outAnimAssetPath.Replace("\\", "/"), charGo.name, avatarSetupUsed,
                    clip.isHumanMotion ? "true" : "false", totalFrames, clip.frameRate, clip.length,
                    matsWithTex, totalMats, errShaders,
                    hipsMinY, hipsMaxY, hipsZSpan, minFootY, minKneeY, minHandY, maxDeltaStr));
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
                UnityEngine.Object.DestroyImmediate(tmpMesh0);
                UnityEngine.Object.DestroyImmediate(tmpMeshSample);
                bodySmr.forceMatrixRecalculationPerRender = prevForce;
                bodySmr.updateWhenOffscreen = prevOffscreen;
                animator.enabled = prevEnabled;
                animator.applyRootMotion = prevRootMotion;
                animator.cullingMode = prevCulling;
            }
        }

        private static void EnsureAssetFolder(string assetFolder)
        {
            string normalized = assetFolder.Replace("\\", "/").TrimEnd('/');
            if (AssetDatabase.IsValidFolder(normalized)) return;
            string[] parts = normalized.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        private static bool HasNaN(Vector3 v) => float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z);

        private static string GetArg(string[] args, string key, string fallback)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return fallback;
        }
    }
}
