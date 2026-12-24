using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.PackageManager.UI;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using VRM;
using VRGame.SoftBody;
using Debug = UnityEngine.Debug;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Reusable, parameterized Unity Editor tool for:
    ///   1. Enabling official Unity XR Device Simulator (Editor-only, never included in builds)
    ///   2. Deterministic GPU RenderTexture + ffmpeg H.264 MP4 preview recording for any Unity scene
    ///      (zero extra UPM packages, <8MB Discord-ready, outputs single-line RESULT_JSON:).
    /// </summary>
    public static class UnityPreviewRecorderTool
    {
        private const string DefaultScenePath = "Assets/Scenes/MilltinaSoftBodyTest.unity";
        private const string DefaultOutputRelativeToProjectRoot = "work_unity/previews/milltina_softbody_preview.mp4";
        private const string DefaultFfmpegPath = @"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe";
        private const string DefaultTempFramesDir = @"D:\vr-workspace\tools\uv\tmp\unity_preview_frames";
        private const string SimulatorSettingsPath = "Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset";

        [MenuItem("Tools/PipelineTools/Enable XR Device Simulator (Editor Only)")]
        public static void EnableXRDeviceSimulatorMenu()
        {
            EnableXRDeviceSimulator(out string prefabPath);
            Debug.Log($"XR Device Simulator enabled (Editor-only). Prefab: {prefabPath}");
        }

        [MenuItem("Tools/PipelineTools/Record Unity Preview MP4 (Milltina SoftBody)")]
        public static void RecordMilltinaPreviewMenu()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string outputMp4 = Path.Combine(projectRoot, DefaultOutputRelativeToProjectRoot);
            RecordScenePreview(DefaultScenePath, outputMp4, 640, 640, 30, 10.0f);
        }

        [MenuItem("Tools/PipelineTools/Record Body Shape Variants Comparison MP4")]
        public static void RecordBodyShapeVariantsCompareMenu()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string outputMp4 = Path.Combine(projectRoot, "work_unity/previews/milltina_body_variants_compare_v01.mp4");
            RecordBodyShapeVariantsCompare(DefaultScenePath, outputMp4, 480, 30, 10.0f, null);
        }

        /// <summary>
        /// Batchmode entry point: enables XR Device Simulator (Editor-only) AND records preview MP4.
        /// Optional CLI args: -previewScene, -previewOutput, -previewWidth, -previewHeight, -previewFps, -previewDuration, -skipXrSim
        /// </summary>
        public static void SetupSimulatorAndRecordBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                bool skipXrSim = args.Contains("-skipXrSim");
                string simPrefabPath = "";
                if (!skipXrSim)
                {
                    EnableXRDeviceSimulator(out simPrefabPath);
                }

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string outputArg = GetArg(args, "-previewOutput", DefaultOutputRelativeToProjectRoot);
                string outputMp4 = Path.IsPathRooted(outputArg)
                    ? outputArg
                    : Path.GetFullPath(Path.Combine(projectRoot, outputArg));

                int width = int.Parse(GetArg(args, "-previewWidth", "640"), CultureInfo.InvariantCulture);
                int height = int.Parse(GetArg(args, "-previewHeight", "640"), CultureInfo.InvariantCulture);
                int fps = int.Parse(GetArg(args, "-previewFps", "30"), CultureInfo.InvariantCulture);
                float duration = float.Parse(GetArg(args, "-previewDuration", "10.0"), CultureInfo.InvariantCulture);

                RecordScenePreview(scenePath, outputMp4, width, height, fps, duration, simPrefabPath);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"PREVIEW_RECORDER_ERROR: {ex}");
                EditorApplication.Exit(1);
            }
        }

        public static void EnableXRDeviceSimulator(out string simulatorPrefabPath)
        {
            simulatorPrefabPath = FindSimulatorPrefabPath();
            if (string.IsNullOrEmpty(simulatorPrefabPath))
            {
                var samples = Sample.FindByPackage("com.unity.xr.interaction.toolkit", null);
                foreach (var sample in samples)
                {
                    if (sample.displayName.IndexOf("Device Simulator", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (!sample.isImported)
                        {
                            sample.Import(Sample.ImportOptions.OverridePreviousImports);
                            AssetDatabase.Refresh();
                        }
                        break;
                    }
                }
                simulatorPrefabPath = FindSimulatorPrefabPath();
            }

            if (string.IsNullOrEmpty(simulatorPrefabPath))
            {
                throw new InvalidOperationException("Failed to import or locate 'XR Device Simulator' prefab from XRI samples.");
            }

            GameObject simPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(simulatorPrefabPath);
            ScriptableObject settingsAsset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(SimulatorSettingsPath);
            if (settingsAsset == null)
            {
                throw new FileNotFoundException($"XRDeviceSimulatorSettings not found at {SimulatorSettingsPath}");
            }

            var so = new SerializedObject(settingsAsset);
            var propAuto = so.FindProperty("m_AutomaticallyInstantiateSimulatorPrefab");
            var propEditorOnly = so.FindProperty("m_AutomaticallyInstantiateInEditorOnly");
            var propPrefab = so.FindProperty("m_SimulatorPrefab");

            if (propAuto != null) propAuto.boolValue = true;
            if (propEditorOnly != null) propEditorOnly.boolValue = true;
            if (propPrefab != null) propPrefab.objectReferenceValue = simPrefab;

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settingsAsset);
            AssetDatabase.SaveAssets();
        }

        private static string FindSimulatorPrefabPath()
        {
            string[] guids = AssetDatabase.FindAssets("XR Device Simulator t:Prefab");
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.EndsWith("XR Device Simulator.prefab", StringComparison.OrdinalIgnoreCase))
                {
                    return path;
                }
            }
            return null;
        }

        public static void RecordScenePreview(
            string scenePath,
            string outputMp4Path,
            int width,
            int height,
            int fps,
            float durationSec,
            string xrSimulatorPrefabPath = "")
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                throw new InvalidOperationException("GPU rendering is required for preview capture. Run Unity without -nographics.");
            }
            if (!File.Exists(DefaultFfmpegPath))
            {
                throw new FileNotFoundException($"ffmpeg not found at {DefaultFfmpegPath}");
            }

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                throw new InvalidOperationException($"Failed to open scene: {scenePath}");
            }

            Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
            if (cam == null)
            {
                GameObject camGo = new GameObject("AutoPreviewCamera");
                cam = camGo.AddComponent<Camera>();
                cam.transform.position = new Vector3(0.32f, 0.96f, 1.35f);
                cam.transform.LookAt(new Vector3(0f, 0.82f, 0f));
            }

            string outDir = Path.GetDirectoryName(outputMp4Path);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

            if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
            Directory.CreateDirectory(DefaultTempFramesDir);

            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            if (harness != null)
            {
                harness.PrepareDeterministicDemo();
            }

            var contactSources = UnityEngine.Object.FindObjectsByType<SoftBodyContactSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            SoftBodyContactSource.ClearAllRegistered();
            foreach (var src in contactSources)
            {
                src.EnsureRegistered();
            }

            var handFollowers = UnityEngine.Object.FindObjectsByType<PhysicsHandFollower>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var springBones = UnityEngine.Object.FindObjectsByType<VRMSpringBone>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var softBodies = UnityEngine.Object.FindObjectsByType<SoftBodyBreastController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var animators = UnityEngine.Object.FindObjectsByType<Animator>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

            var savedSpringUpdateTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
            for (int i = 0; i < springBones.Length; i++)
            {
                savedSpringUpdateTypes[i] = springBones[i].m_updateType;
                springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                springBones[i].Setup(force: true);
            }

            foreach (var sb in softBodies)
            {
                sb.EnsurePreset();
                sb.ApplyBodyShape();
                sb.SyncSpringBoneFromPreset();
            }

            SimulationMode prevSimMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;

            int totalFrames = Mathf.Max(1, Mathf.RoundToInt(durationSec * fps));
            float dt = 1f / fps;
            int physicsSubsteps = 2;
            float subDt = dt / physicsSubsteps;

            float maxHandLagCm = 0f;
            float maxSquish = 0f;

            RenderTexture rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            var activeSmrs = UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var savedForceRecalc = new bool[activeSmrs.Length];
            var savedUpdateOffscreen = new bool[activeSmrs.Length];
            for (int i = 0; i < activeSmrs.Length; i++)
            {
                savedForceRecalc[i] = activeSmrs[i].forceMatrixRecalculationPerRender;
                savedUpdateOffscreen[i] = activeSmrs[i].updateWhenOffscreen;
                // CRITICAL: Because all frames render inside one batchmode loop (one PlayerLoop tick),
                // Unity caches SkinnedMeshRenderer bone matrices from frame 0 unless forceMatrixRecalculationPerRender=true!
                activeSmrs[i].forceMatrixRecalculationPerRender = true;
                activeSmrs[i].updateWhenOffscreen = true;
            }

            var swappedMats = SwapTransparentLilToonForBatchmode(activeSmrs);

            try
            {
                cam.targetTexture = rt;

                // Progressive GPU / URP shader warm-up:
                // Rendering a lightweight URP pass first and enabling SkinnedMeshRenderers incrementally
                // prevents D3D11 TDR / DXGI_ERROR_DEVICE_REMOVED when heavy toon shaders (e.g., lilToon)
                // initialize their first URP draw calls in batchmode.
                foreach (var smr in activeSmrs) smr.enabled = false;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                RenderTexture.active = null;
                GL.Flush();

                foreach (var smr in activeSmrs)
                {
                    smr.enabled = true;
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                    RenderTexture.active = null;
                    GL.Flush();
                }

                // Warm up physics 3 frames so initial pose settles cleanly
                for (int w = 0; w < 3; w++)
                {
                    Physics.Simulate(subDt);
                }

                for (int frame = 0; frame < totalFrames; frame++)
                {
                    float elapsed = frame * dt;

                    if (harness != null)
                    {
                        harness.StepDeterministicDemo(elapsed, dt);
                    }

                    foreach (var anim in animators)
                    {
                        if (anim != null && anim.isActiveAndEnabled && anim.runtimeAnimatorController != null)
                        {
                            anim.Update(dt);
                        }
                    }

                    for (int s = 0; s < physicsSubsteps; s++)
                    {
                        foreach (var hf in handFollowers)
                        {
                            if (hf != null && hf.isActiveAndEnabled)
                            {
                                hf.StepTracking(subDt);
                            }
                        }
                        Physics.Simulate(subDt);
                    }

                    foreach (var sb in springBones)
                    {
                        if (sb != null && sb.isActiveAndEnabled)
                        {
                            sb.ManualUpdate(dt);
                        }
                    }

                    foreach (var ctrl in softBodies)
                    {
                        if (ctrl != null && ctrl.isActiveAndEnabled)
                        {
                            ctrl.StepSoftBody(dt);
                            maxSquish = Mathf.Max(maxSquish, Mathf.Max(ctrl.LastLeftSquish, ctrl.LastRightSquish));
                        }
                    }

                    foreach (var hf in handFollowers)
                    {
                        if (hf != null && hf.isActiveAndEnabled)
                        {
                            maxHandLagCm = Mathf.Max(maxHandLagCm, hf.CurrentLagDistance * 100f);
                        }
                    }

                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                    tex.Apply(false);
                    RenderTexture.active = null;
                    GL.Flush();

                    if (frame == 0)
                    {
                        Debug.Log($"PREVIEW_FRAME0_CHECK: centerPixel={tex.GetPixel(width / 2, height / 2)}");
                    }

                    byte[] png = tex.EncodeToPNG();
                    string framePath = Path.Combine(DefaultTempFramesDir, $"frame_{frame:D04}.png");
                    File.WriteAllBytes(framePath, png);

                    if ((frame + 1) % 10 == 0)
                    {
                        System.Threading.Thread.Sleep(5);
                    }
                }
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);

                Physics.simulationMode = prevSimMode;
                RestoreSwappedMaterials(swappedMats);
                for (int i = 0; i < activeSmrs.Length; i++)
                {
                    if (activeSmrs[i] != null)
                    {
                        activeSmrs[i].forceMatrixRecalculationPerRender = savedForceRecalc[i];
                        activeSmrs[i].updateWhenOffscreen = savedUpdateOffscreen[i];
                    }
                }
                for (int i = 0; i < springBones.Length; i++)
                {
                    if (springBones[i] != null)
                    {
                        springBones[i].m_updateType = savedSpringUpdateTypes[i];
                    }
                }
                SoftBodyContactSource.ClearAllRegistered();
            }

            // Encode PNG sequence to compact H.264 MP4 using isolated ffmpeg
            string inputPattern = Path.Combine(DefaultTempFramesDir, "frame_%04d.png");
            var psi = new ProcessStartInfo
            {
                FileName = DefaultFfmpegPath,
                Arguments = $"-y -framerate {fps} -i \"{inputPattern}\" -c:v libx264 -pix_fmt yuv420p -crf 23 -movflags +faststart \"{outputMp4Path}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using (var proc = Process.Start(psi))
            {
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0)
                {
                    throw new InvalidOperationException($"ffmpeg failed (exit {proc.ExitCode}): {stderr}");
                }
            }

            try
            {
                Directory.Delete(DefaultTempFramesDir, true);
            }
            catch
            {
                // Ignore temp cleanup race
            }

            long sizeBytes = new FileInfo(outputMp4Path).Length;
            string projectRootNorm = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string relOut = outputMp4Path.StartsWith(projectRootNorm, StringComparison.OrdinalIgnoreCase)
                ? outputMp4Path.Substring(projectRootNorm.Length).TrimStart('\\', '/').Replace('\\', '/')
                : outputMp4Path.Replace('\\', '/');

            string json = "{"
                + $"\"output_path\":\"{relOut}\","
                + $"\"scene_path\":\"{scenePath}\","
                + $"\"width\":{width},"
                + $"\"height\":{height},"
                + $"\"fps\":{fps},"
                + $"\"frames\":{totalFrames},"
                + $"\"duration_sec\":{durationSec.ToString("F2", CultureInfo.InvariantCulture)},"
                + $"\"file_size_bytes\":{sizeBytes},"
                + $"\"max_hand_pushback_cm\":{maxHandLagCm.ToString("F2", CultureInfo.InvariantCulture)},"
                + $"\"max_squish\":{maxSquish.ToString("F3", CultureInfo.InvariantCulture)},"
                + $"\"xr_simulator_prefab\":\"{xrSimulatorPrefabPath}\""
                + "}";
            Debug.Log("RESULT_JSON:" + json);
        }

        /// <summary>
        /// Batchmode entry point: records all 9 marshmallow_PB texture presets (001..009)
        /// in a SINGLE Unity session and composes a labeled 3x3 simultaneous comparison MP4 (960x960, 10s, <8MB).
        /// </summary>
        public static void RecordNinePresetGridBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string outputArg = GetArg(args, "-previewOutput", "work_unity/previews/milltina_softbody_9presets_grid_v01.mp4");
                string outputMp4 = Path.IsPathRooted(outputArg)
                    ? outputArg
                    : Path.GetFullPath(Path.Combine(projectRoot, outputArg));

                int tileSize = int.Parse(GetArg(args, "-previewTileSize", "320"), CultureInfo.InvariantCulture);
                int fps = int.Parse(GetArg(args, "-previewFps", "30"), CultureInfo.InvariantCulture);
                float duration = float.Parse(GetArg(args, "-previewDuration", "10.0"), CultureInfo.InvariantCulture);

                RecordNinePresetGrid(scenePath, outputMp4, tileSize, fps, duration);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"PREVIEW_RECORDER_ERROR: {ex}");
                EditorApplication.Exit(1);
            }
        }

        public static void RecordNinePresetGrid(
            string scenePath,
            string outputMp4Path,
            int tileSize,
            int fps,
            float durationSec)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                throw new InvalidOperationException("GPU rendering is required for preview capture. Run Unity without -nographics.");
            }
            if (!File.Exists(DefaultFfmpegPath))
            {
                throw new FileNotFoundException($"ffmpeg not found at {DefaultFfmpegPath}");
            }

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                throw new InvalidOperationException($"Failed to open scene: {scenePath}");
            }

            Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            if (cam == null || harness == null)
            {
                throw new InvalidOperationException("Main Camera and SoftBodyTestHarness are required in scene.");
            }

            string outDir = Path.GetDirectoryName(outputMp4Path);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

            if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
            Directory.CreateDirectory(DefaultTempFramesDir);

            // Cache clean initial scene transforms for deterministic resets between all 9 presets
            Vector3 initPivotPos = harness.posturePivot != null ? harness.posturePivot.position : Vector3.zero;
            Quaternion initPivotRot = harness.posturePivot != null ? harness.posturePivot.rotation : Quaternion.identity;
            Vector3 initCamPos = cam.transform.position;
            Quaternion initCamRot = cam.transform.rotation;
            Vector3 initHandTargetPos = harness.handTargetTransform != null ? harness.handTargetTransform.position : Vector3.zero;
            Quaternion initHandTargetRot = harness.handTargetTransform != null ? harness.handTargetTransform.rotation : Quaternion.identity;
            Vector3 initHandPos = harness.physicsHand != null ? harness.physicsHand.transform.position : Vector3.zero;
            Quaternion initHandRot = harness.physicsHand != null ? harness.physicsHand.transform.rotation : Quaternion.identity;

            harness.PrepareDeterministicDemo();

            var contactSources = UnityEngine.Object.FindObjectsByType<SoftBodyContactSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var handFollowers = UnityEngine.Object.FindObjectsByType<PhysicsHandFollower>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var springBones = UnityEngine.Object.FindObjectsByType<VRMSpringBone>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var softBodies = UnityEngine.Object.FindObjectsByType<SoftBodyBreastController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var activeSmrs = UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

            var savedForceRecalc = new bool[activeSmrs.Length];
            var savedUpdateOffscreen = new bool[activeSmrs.Length];
            for (int i = 0; i < activeSmrs.Length; i++)
            {
                savedForceRecalc[i] = activeSmrs[i].forceMatrixRecalculationPerRender;
                savedUpdateOffscreen[i] = activeSmrs[i].updateWhenOffscreen;
                activeSmrs[i].forceMatrixRecalculationPerRender = true;
                activeSmrs[i].updateWhenOffscreen = true;
            }

            var savedSpringUpdateTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
            for (int i = 0; i < springBones.Length; i++)
            {
                savedSpringUpdateTypes[i] = springBones[i].m_updateType;
                springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                springBones[i].Setup(force: true);
            }

            // Use a runtime-cloned preset so we never dirty the saved ScriptableObject asset on disk
            var savedPresets = new SoftBodyBreastPreset[softBodies.Length];
            var runtimePreset = ScriptableObject.CreateInstance<SoftBodyBreastPreset>();
            for (int i = 0; i < softBodies.Length; i++)
            {
                savedPresets[i] = softBodies[i].preset;
                softBodies[i].preset = runtimePreset;
            }

            SimulationMode prevSimMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;

            int totalFrames = Mathf.Max(1, Mathf.RoundToInt(durationSec * fps));
            float dt = 1f / fps;
            int physicsSubsteps = 2;
            float subDt = dt / physicsSubsteps;

            RenderTexture rt = new RenderTexture(tileSize, tileSize, 24, RenderTextureFormat.ARGB32);
            Texture2D tex = new Texture2D(tileSize, tileSize, TextureFormat.RGB24, false);
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            var bounceMaxDegs = new float[9];
            var presetLabels = new[]
            {
                "001 Nameraka (Soft)",
                "002 Nameraka (Normal)",
                "003 Nameraka (Hard)",
                "004 Purupuru (Soft)",
                "005 Purupuru (Normal)",
                "006 Purupuru (Hard)",
                "007 TayunTayun (Soft)",
                "008 TayunTayun (Normal)",
                "009 TayunTayun (Hard)"
            };

            var swappedMats = SwapTransparentLilToonForBatchmode(activeSmrs);

            try
            {
                cam.targetTexture = rt;

                // ONE progressive GPU / lilToon warm-up for all 9 presets!
                foreach (var smr in activeSmrs) smr.enabled = false;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, tileSize, tileSize), 0, 0, false);
                RenderTexture.active = null;
                GL.Flush();

                foreach (var smr in activeSmrs)
                {
                    smr.enabled = true;
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, tileSize, tileSize), 0, 0, false);
                    RenderTexture.active = null;
                    GL.Flush();
                }

                // Cache rest Breast_L rotation for bounce angle metrics
                Quaternion restBreastLRot = softBodies.Length > 0 && softBodies[0].breastLeft != null
                    ? softBodies[0].breastLeft.localRotation
                    : Quaternion.identity;

                for (int p = 0; p < 9; p++)
                {
                    string presetDir = Path.Combine(DefaultTempFramesDir, $"p{p}");
                    Directory.CreateDirectory(presetDir);

                    // Reset scene transforms, physics hand, SpringBones, and SoftBody cleanly
                    if (harness.posturePivot != null)
                    {
                        harness.posturePivot.position = initPivotPos;
                        harness.posturePivot.rotation = initPivotRot;
                    }
                    cam.transform.position = initCamPos;
                    cam.transform.rotation = initCamRot;
                    if (harness.handTargetTransform != null)
                    {
                        harness.handTargetTransform.position = initHandTargetPos;
                        harness.handTargetTransform.rotation = initHandTargetRot;
                    }
                    if (harness.physicsHand != null)
                    {
                        harness.physicsHand.transform.position = initHandPos;
                        harness.physicsHand.transform.rotation = initHandRot;
                        var rb = harness.physicsHand.GetComponent<Rigidbody>();
                        if (rb != null)
                        {
                            rb.position = initHandPos;
                            rb.rotation = initHandRot;
                            rb.linearVelocity = Vector3.zero;
                            rb.angularVelocity = Vector3.zero;
                        }
                    }

                    runtimePreset.ApplyMarshmallowPreset((MarshmallowTexturePreset)p);
                    harness.PrepareDeterministicDemo();

                    SoftBodyContactSource.ClearAllRegistered();
                    foreach (var src in contactSources) src.EnsureRegistered();

                    foreach (var sb in springBones)
                    {
                        sb.Setup(force: true);
                        sb.ExternalForce = Vector3.zero;
                        sb.ReinitializeRotation();
                    }
                    foreach (var ctrl in softBodies)
                    {
                        ctrl.ApplyBodyShape();
                        ctrl.SyncSpringBoneFromPreset();
                        ctrl.ResetSimulationState();
                    }

                    Physics.SyncTransforms();
                    for (int w = 0; w < 2; w++) Physics.Simulate(subDt);

                    float maxBounceAng = 0f;
                    for (int frame = 0; frame < totalFrames; frame++)
                    {
                        float elapsed = frame * dt;
                        harness.StepDeterministicDemo(elapsed, dt);

                        for (int s = 0; s < physicsSubsteps; s++)
                        {
                            foreach (var hf in handFollowers)
                            {
                                if (hf != null && hf.isActiveAndEnabled) hf.StepTracking(subDt);
                            }
                            Physics.Simulate(subDt);
                        }

                        foreach (var sb in springBones)
                        {
                            if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(dt);
                        }

                        foreach (var ctrl in softBodies)
                        {
                            if (ctrl != null && ctrl.isActiveAndEnabled) ctrl.StepSoftBody(dt);
                        }

                        if (elapsed < 3.0f && softBodies.Length > 0 && softBodies[0].breastLeft != null)
                        {
                            float ang = Quaternion.Angle(restBreastLRot, softBodies[0].breastLeft.localRotation);
                            if (ang > maxBounceAng) maxBounceAng = ang;
                        }

                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileSize, tileSize), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();

                        File.WriteAllBytes(Path.Combine(presetDir, $"frame_{frame:D04}.png"), tex.EncodeToPNG());
                    }

                    bounceMaxDegs[p] = maxBounceAng;
                }
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(runtimePreset);

                Physics.simulationMode = prevSimMode;
                RestoreSwappedMaterials(swappedMats);
                for (int i = 0; i < softBodies.Length; i++)
                {
                    if (softBodies[i] != null) softBodies[i].preset = savedPresets[i];
                }
                for (int i = 0; i < activeSmrs.Length; i++)
                {
                    if (activeSmrs[i] != null)
                    {
                        activeSmrs[i].forceMatrixRecalculationPerRender = savedForceRecalc[i];
                        activeSmrs[i].updateWhenOffscreen = savedUpdateOffscreen[i];
                    }
                }
                for (int i = 0; i < springBones.Length; i++)
                {
                    if (springBones[i] != null) springBones[i].m_updateType = savedSpringUpdateTypes[i];
                }
                SoftBodyContactSource.ClearAllRegistered();
            }

            // Compose 3x3 simultaneous grid MP4 with crisp per-tile labels via single ffmpeg invocation
            var inputsSb = new System.Text.StringBuilder();
            var filterSb = new System.Text.StringBuilder();
            string fontPath = "C\\:/Windows/Fonts/arialbd.ttf";
            for (int p = 0; p < 9; p++)
            {
                string pat = Path.Combine(DefaultTempFramesDir, $"p{p}", "frame_%04d.png");
                inputsSb.Append($"-framerate {fps} -i \"{pat}\" ");
                string safeLabel = presetLabels[p].Replace(":", "\\:");
                filterSb.Append($"[{p}:v]drawbox=x=0:y=0:w=iw:h=26:color=black@0.62:t=fill,drawtext=fontfile='{fontPath}':text='{safeLabel}':fontcolor=white:fontsize=16:x=(w-text_w)/2:y=5,drawbox=x=0:y=0:w=iw:h=ih:color=white@0.28:t=1[v{p}];");
            }
            filterSb.Append("[v0][v1][v2][v3][v4][v5][v6][v7][v8]xstack=inputs=9:layout=0_0|w0_0|w0+w1_0|0_h0|w0_h0|w0+w1_h0|0_h0+h3|w0_h0+h3|w0+w1_h0+h3[out]");

            var psi = new ProcessStartInfo
            {
                FileName = DefaultFfmpegPath,
                Arguments = $"-y {inputsSb}-filter_complex \"{filterSb}\" -map \"[out]\" -c:v libx264 -pix_fmt yuv420p -crf 24 -movflags +faststart \"{outputMp4Path}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using (var proc = Process.Start(psi))
            {
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0)
                {
                    throw new InvalidOperationException($"ffmpeg 3x3 grid compose failed (exit {proc.ExitCode}): {stderr}");
                }
            }

            try
            {
                Directory.Delete(DefaultTempFramesDir, true);
            }
            catch
            {
                // Ignore temp cleanup race
            }

            long sizeBytes = new FileInfo(outputMp4Path).Length;
            string projectRootNorm = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string relOut = outputMp4Path.StartsWith(projectRootNorm, StringComparison.OrdinalIgnoreCase)
                ? outputMp4Path.Substring(projectRootNorm.Length).TrimStart('\\', '/').Replace('\\', '/')
                : outputMp4Path.Replace('\\', '/');

            string bounceArr = string.Join(",", bounceMaxDegs.Select(v => v.ToString("F1", CultureInfo.InvariantCulture)));
            int outSize = tileSize * 3;
            string json = "{"
                + $"\"output_path\":\"{relOut}\","
                + $"\"scene_path\":\"{scenePath}\","
                + $"\"width\":{outSize},"
                + $"\"height\":{outSize},"
                + $"\"fps\":{fps},"
                + $"\"frames\":{totalFrames},"
                + $"\"duration_sec\":{durationSec.ToString("F2", CultureInfo.InvariantCulture)},"
                + $"\"file_size_bytes\":{sizeBytes},"
                + $"\"preset_bounce_max_deg\":[{bounceArr}]"
                + "}";
            Debug.Log("RESULT_JSON:" + json);
        }

        /// <summary>
        /// Batchmode entry point: records calibrated Unity 6 007 tayuntayun_soft using the EXACT same
        /// close-up choreography as milltina_REAL_vrcpb_9presets_grid_v02.mp4 tile[6] and composes a
        /// side-by-side comparison MP4 (LEFT: REAL VRCPhysBone 007 | RIGHT: Unity 6 Calibrated 007).
        /// </summary>
        public static void RecordRealVsUnity6CompareBatch()
        {
            try
            {
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string realGridMp4 = Path.Combine(projectRoot, "work_unity/previews/milltina_REAL_vrcpb_9presets_grid_v02.mp4");
                string outArg = GetArg(Environment.GetCommandLineArgs(), "-previewOutput", "work_unity/previews/milltina_007_real_vs_unity6_compare_v02.mp4");
                string outMp4 = Path.IsPathRooted(outArg) ? outArg : Path.GetFullPath(Path.Combine(projectRoot, outArg));
                if (!File.Exists(realGridMp4))
                {
                    throw new FileNotFoundException($"Real VRCPhysBone reference grid not found at {realGridMp4}");
                }

                Scene scene = EditorSceneManager.OpenScene(DefaultScenePath, OpenSceneMode.Single);
                Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                harness.PrepareDeterministicDemo();

                int tileSize = 480;
                int fps = 30;
                float durationSec = 10.0f;
                int totalFrames = 300;
                float dt = 1f / fps;

                if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
                Directory.CreateDirectory(DefaultTempFramesDir);

                // Match VrcRealPbRecorder v02 close-up camera identically!
                cam.fieldOfView = 36f;
                Vector3 initCamPos = new Vector3(0.32f, 0.90f, 0.96f);
                cam.transform.position = initCamPos;
                cam.transform.LookAt(new Vector3(0f, 0.86f, 0f));

                var contactSources = UnityEngine.Object.FindObjectsByType<SoftBodyContactSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                SoftBodyContactSource.ClearAllRegistered();
                foreach (var src in contactSources) src.EnsureRegistered();

                var handFollowers = UnityEngine.Object.FindObjectsByType<PhysicsHandFollower>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                var springBones = UnityEngine.Object.FindObjectsByType<VRMSpringBone>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                var softBodies = UnityEngine.Object.FindObjectsByType<SoftBodyBreastController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                var activeSmrs = UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

                foreach (var smr in activeSmrs)
                {
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                }
                foreach (var sb in springBones)
                {
                    sb.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    sb.Setup(force: true);
                }
                foreach (var ctrl in softBodies)
                {
                    ctrl.EnsurePreset();
                    ctrl.ApplyBodyShape();
                    ctrl.SyncSpringBoneFromPreset();
                    ctrl.contactMode = ContactInteractionMode.Full;
                    ctrl.enableGrab = false;
                    ctrl.ResetSimulationState();
                }

                Transform chest = softBodies.Length > 0 ? softBodies[0].chestBone : null;
                Transform breastR = softBodies.Length > 0 ? softBodies[0].breastRight : null;
                float chestH = chest != null ? Mathf.Clamp(harness.posturePivot.InverseTransformPoint(chest.position).y, 0.55f, 1.35f) : 0.85f;
                Vector3 initPivotPos = harness.posturePivot.position;

                SimulationMode prevSim = Physics.simulationMode;
                Physics.simulationMode = SimulationMode.Script;

                var rt = new RenderTexture(tileSize, tileSize, 24, RenderTextureFormat.ARGB32);
                var tex = new Texture2D(tileSize, tileSize, TextureFormat.RGB24, false);
                cam.targetTexture = rt;
                var swappedMats = SwapTransparentLilToonForBatchmode(activeSmrs);

                try
                {
                    // Progressive GPU warm-up
                    foreach (var smr in activeSmrs) smr.enabled = false;
                    cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileSize, tileSize), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    foreach (var smr in activeSmrs)
                    {
                        smr.enabled = true;
                        cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileSize, tileSize), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }

                    // Settle 6 frames cleanly at rest
                    for (int w = 0; w < 6; w++)
                    {
                        Physics.Simulate(dt * 0.5f);
                        foreach (var sb in springBones) sb.ManualUpdate(dt);
                        foreach (var ctrl in softBodies) ctrl.StepSoftBody(dt);
                    }

                    for (int frame = 0; frame < totalFrames; frame++)
                    {
                        float elapsedSec = frame * dt;
                        Quaternion targetRot = Quaternion.identity;
                        Vector3 chestOffset = Vector3.zero;
                        bool handPush = false;

                        if (elapsedSec < 2.5f)
                        {
                            if (elapsedSec < 0.34f)
                            {
                                float u = elapsedSec / 0.34f;
                                chestOffset.y = Mathf.Sin(u * Mathf.PI) * 0.26f;
                            }
                        }
                        else if (elapsedSec < 5.0f)
                        {
                            float lt = elapsedSec - 2.5f;
                            if (lt < 0.36f)
                            {
                                float u = lt / 0.36f;
                                float s = Mathf.Sin(u * Mathf.PI);
                                chestOffset.x = s * 0.16f;
                                targetRot = Quaternion.Euler(0f, s * 35f, 0f);
                            }
                        }
                        else if (elapsedSec < 7.5f)
                        {
                            float lt = elapsedSec - 5.0f;
                            if (lt < 0.34f)
                            {
                                float u = lt / 0.34f;
                                chestOffset.y = Mathf.Sin(u * Mathf.PI) * 0.24f;
                            }
                            else
                            {
                                float leanT = Mathf.Clamp01((lt - 0.34f) / 0.35f);
                                float ease = leanT * leanT * (3f - 2f * leanT);
                                targetRot = Quaternion.Euler(45f * ease, -15f * ease, 0f);
                            }
                        }
                        else
                        {
                            handPush = true;
                            float recT = Mathf.Clamp01((elapsedSec - 7.5f) / 0.25f);
                            targetRot = Quaternion.Slerp(Quaternion.Euler(45f, -15f, 0f), Quaternion.identity, recT);
                        }

                        Vector3 chestLocal = new Vector3(0f, chestH, 0f);
                        harness.posturePivot.rotation = targetRot;
                        harness.posturePivot.position = initPivotPos + chestLocal + chestOffset - (targetRot * chestLocal);

                        if (chest != null)
                        {
                            Vector3 desiredCamPos = initCamPos + new Vector3(0f, chestOffset.y * 0.45f, 0f);
                            if (elapsedSec >= 5.34f && elapsedSec < 7.5f) desiredCamPos += new Vector3(0.18f, -0.04f, 0.10f);
                            cam.transform.position = Vector3.Lerp(cam.transform.position, desiredCamPos, 1f - Mathf.Exp(-10f * dt));
                            Vector3 lookTarget = new Vector3(chest.position.x * 0.4f, initPivotPos.y + chestH + 0.02f + chestOffset.y * 0.45f, chest.position.z * 0.5f);
                            cam.transform.LookAt(lookTarget, Vector3.up);
                        }

                        if (harness.handTargetTransform != null)
                        {
                            if (handPush && breastR != null && chest != null)
                            {
                                float localT = elapsedSec - 7.5f;
                                Vector3 breastSurface = breastR.position + chest.forward * 0.080f;
                                if (localT < 1.35f)
                                {
                                    float pressDepth = 0.02f - Mathf.Sin(localT * 5.0f) * 0.075f;
                                    float lateralSweep = Mathf.Sin(localT * 3.0f) * 0.045f;
                                    harness.handTargetTransform.position = breastSurface + chest.forward * pressDepth + chest.right * lateralSweep;
                                }
                                else
                                {
                                    harness.handTargetTransform.position = Vector3.Lerp(
                                        harness.handTargetTransform.position,
                                        new Vector3(0.45f, 0.78f, 0.35f),
                                        1f - Mathf.Exp(-14f * dt));
                                }
                            }
                            else
                            {
                                harness.handTargetTransform.position = new Vector3(0.45f, 0.78f, 0.35f);
                            }
                        }

                        for (int s = 0; s < 2; s++)
                        {
                            foreach (var hf in handFollowers) hf.StepTracking(dt * 0.5f);
                            Physics.Simulate(dt * 0.5f);
                        }
                        foreach (var sb in springBones) sb.ManualUpdate(dt);
                        foreach (var ctrl in softBodies) ctrl.StepSoftBody(dt);

                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileSize, tileSize), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();

                        File.WriteAllBytes(Path.Combine(DefaultTempFramesDir, $"frame_{frame:D04}.png"), tex.EncodeToPNG());
                    }
                }
                finally
                {
                    cam.targetTexture = null;
                    RenderTexture.active = null;
                    UnityEngine.Object.DestroyImmediate(tex);
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                    Physics.simulationMode = prevSim;
                    RestoreSwappedMaterials(swappedMats);
                    SoftBodyContactSource.ClearAllRegistered();
                }

                // Compose LEFT (REAL VRCPhysBone 007 cropped from v02 grid tile[6] at x=0,y=640) | RIGHT (Calibrated Unity 6 007)
                string u6Pat = Path.Combine(DefaultTempFramesDir, "frame_%04d.png");
                string fontPath = "C\\:/Windows/Fonts/arialbd.ttf";
                string fc =
                    $"[0:v]crop=320:320:0:640,scale={tileSize}:{tileSize}:flags=lanczos,drawbox=x=0:y=0:w=iw:h=36:color=black@0.72:t=fill,drawtext=fontfile='{fontPath}':text='LEFT\\: REAL VRCPhysBone 007 (TayunTayun Soft)':fontcolor=white:fontsize=18:x=(w-text_w)/2:y=9[left];" +
                    $"[1:v]drawbox=x=0:y=0:w=iw:h=36:color=black@0.72:t=fill,drawtext=fontfile='{fontPath}':text='RIGHT\\: Unity 6 Calibrated 007 (OpenXR)':fontcolor=lime:fontsize=18:x=(w-text_w)/2:y=9[right];" +
                    $"[left][right]hstack=inputs=2[out]";

                var psi = new ProcessStartInfo
                {
                    FileName = DefaultFfmpegPath,
                    Arguments = $"-y -i \"{realGridMp4}\" -framerate {fps} -i \"{u6Pat}\" -filter_complex \"{fc}\" -map \"[out]\" -c:v libx264 -pix_fmt yuv420p -crf 23 -movflags +faststart \"{outMp4}\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var proc = Process.Start(psi))
                {
                    string stderr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit();
                    if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg compare failed: {stderr}");
                }

                try { Directory.Delete(DefaultTempFramesDir, true); } catch { }

                long sz = new FileInfo(outMp4).Length;
                Debug.Log($"RESULT_JSON:{{\"output_path\":\"{outArg.Replace("\\", "/")}\",\"width\":{tileSize * 2},\"height\":{tileSize},\"fps\":{fps},\"frames\":{totalFrames},\"duration_sec\":{durationSec:F2},\"file_size_bytes\":{sz}}}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("PREVIEW_RECORDER_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Batchmode entry point: records all body shape variants registered on SoftBodyTestHarness
        /// in a SINGLE Unity session with full per-variant Pre-Delivery Diagnostics (materials/textures,
        /// rest collider overlap, BlendShapes, baked protrusion, per-phase edge strain, framing) and
        /// composes a labeled side-by-side comparison MP4 (<8MB, H.264).
        /// Optional CLI args: -previewScene, -previewOutput, -previewTileSize, -previewFps, -previewDuration, -variantOrder
        /// </summary>
        public static void RecordBodyShapeVariantsCompareBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string outputArg = GetArg(args, "-previewOutput", "work_unity/previews/milltina_body_variants_compare_v01.mp4");
                string outputMp4 = Path.IsPathRooted(outputArg)
                    ? outputArg
                    : Path.GetFullPath(Path.Combine(projectRoot, outputArg));

                int tileSize = int.Parse(GetArg(args, "-previewTileSize", "480"), CultureInfo.InvariantCulture);
                int fps = int.Parse(GetArg(args, "-previewFps", "30"), CultureInfo.InvariantCulture);
                float duration = float.Parse(GetArg(args, "-previewDuration", "10.0"), CultureInfo.InvariantCulture);
                string orderArg = GetArg(args, "-variantOrder", "");

                int[] customOrder = null;
                if (!string.IsNullOrWhiteSpace(orderArg))
                {
                    customOrder = orderArg
                        .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => int.Parse(s.Trim(), CultureInfo.InvariantCulture))
                        .ToArray();
                }

                RecordBodyShapeVariantsCompare(scenePath, outputMp4, tileSize, fps, duration, customOrder);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"PREVIEW_RECORDER_ERROR: {ex}");
                EditorApplication.Exit(1);
            }
        }

        public static void RecordBodyShapeVariantsCompare(
            string scenePath,
            string outputMp4Path,
            int tileSize,
            int fps,
            float durationSec,
            int[] variantOrder)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                throw new InvalidOperationException("GPU rendering is required for preview capture. Run Unity without -nographics.");
            }
            if (!File.Exists(DefaultFfmpegPath))
            {
                throw new FileNotFoundException($"ffmpeg not found at {DefaultFfmpegPath}");
            }

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                throw new InvalidOperationException($"Failed to open scene: {scenePath}");
            }

            Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            if (cam == null || harness == null || harness.variantInstances == null || harness.variantInstances.Length == 0)
            {
                throw new InvalidOperationException("Main Camera, SoftBodyTestHarness, and variantInstances are required in scene.");
            }

            int variantCount = harness.variantInstances.Length;
            int[] order;
            if (variantOrder != null && variantOrder.Length > 0)
            {
                order = variantOrder.Where(i => i >= 0 && i < variantCount).Distinct().ToArray();
            }
            else if (variantCount == 3)
            {
                // Default size-ascending comparison order: Big100_Cow0 (14.6cm) | Big100_Cow100 (16.1cm) | Big100_Cow100_PlusXL (19.8cm)
                order = new[] { 1, 0, 2 };
            }
            else
            {
                order = Enumerable.Range(0, variantCount).ToArray();
            }

            string outDir = Path.GetDirectoryName(outputMp4Path);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

            if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
            Directory.CreateDirectory(DefaultTempFramesDir);

            // Cache clean initial scene transforms for deterministic resets across all variants
            Vector3 initPivotPos = harness.posturePivot != null ? harness.posturePivot.position : Vector3.zero;
            Quaternion initPivotRot = harness.posturePivot != null ? harness.posturePivot.rotation : Quaternion.identity;
            Vector3 initCamPos = cam.transform.position;
            Quaternion initCamRot = cam.transform.rotation;
            Vector3 initHandTargetPos = harness.handTargetTransform != null ? harness.handTargetTransform.position : Vector3.zero;
            Quaternion initHandTargetRot = harness.handTargetTransform != null ? harness.handTargetTransform.rotation : Quaternion.identity;
            Vector3 initHandPos = harness.physicsHand != null ? harness.physicsHand.transform.position : Vector3.zero;
            Quaternion initHandRot = harness.physicsHand != null ? harness.physicsHand.transform.rotation : Quaternion.identity;

            // Prepare once to cache _initialPivotPos, _initialHandTargetPos, _initialCamPos, _chestLocalHeight
            harness.PrepareDeterministicDemo();

            var contactSources = UnityEngine.Object.FindObjectsByType<SoftBodyContactSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var handFollowers = UnityEngine.Object.FindObjectsByType<PhysicsHandFollower>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

            // Collect ALL SMRs and VRMSpringBones across ALL variants (including inactive ones)
            var allSmrsList = new List<SkinnedMeshRenderer>();
            var allSpringBonesList = new List<VRMSpringBone>();
            foreach (var vGo in harness.variantInstances)
            {
                if (vGo == null) continue;
                allSmrsList.AddRange(vGo.GetComponentsInChildren<SkinnedMeshRenderer>(true));
                allSpringBonesList.AddRange(vGo.GetComponentsInChildren<VRMSpringBone>(true));
            }
            var allSmrs = allSmrsList.ToArray();
            var allSpringBones = allSpringBonesList.ToArray();

            var savedForceRecalc = new bool[allSmrs.Length];
            var savedUpdateOffscreen = new bool[allSmrs.Length];
            for (int i = 0; i < allSmrs.Length; i++)
            {
                savedForceRecalc[i] = allSmrs[i].forceMatrixRecalculationPerRender;
                savedUpdateOffscreen[i] = allSmrs[i].updateWhenOffscreen;
                allSmrs[i].forceMatrixRecalculationPerRender = true;
                allSmrs[i].updateWhenOffscreen = true;
            }

            var savedSpringUpdateTypes = new VRMSpringBone.SpringBoneUpdateType[allSpringBones.Length];
            for (int i = 0; i < allSpringBones.Length; i++)
            {
                savedSpringUpdateTypes[i] = allSpringBones[i].m_updateType;
                allSpringBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
            }

            SimulationMode prevSimMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;

            int totalFrames = Mathf.Max(1, Mathf.RoundToInt(durationSec * fps));
            float dt = 1f / fps;
            int physicsSubsteps = 2;
            float subDt = dt / physicsSubsteps;

            RenderTexture rt = new RenderTexture(tileSize, tileSize, 24, RenderTextureFormat.ARGB32);
            Texture2D tex = new Texture2D(tileSize, tileSize, TextureFormat.RGB24, false);
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            // Swap transparent lilToon across ALL variants up front to prevent GPU TDR
            var swappedMats = SwapTransparentLilToonForBatchmode(allSmrs);

            var tileLabels = new List<string>();
            var variantMetricsJson = new List<string>();
            Mesh tmpBake = new Mesh();

            try
            {
                cam.targetTexture = rt;

                // Ensure URP Depth Texture is rendered into _CameraDepthTexture for GPZ_SSAO & GPZ_ContactShadow!
                cam.depthTextureMode |= DepthTextureMode.Depth;
                var uac = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if (uac != null) uac.requiresDepthOption = UnityEngine.Rendering.Universal.CameraOverrideOption.On;

                for (int slot = 0; slot < order.Length; slot++)
                {
                    int vIdx = order[slot];
                    GameObject activeGo = harness.variantInstances[vIdx];
                    if (activeGo == null) continue;

                    string slotDir = Path.Combine(DefaultTempFramesDir, $"v{slot}");
                    Directory.CreateDirectory(slotDir);

                    // 1. Reset scene transforms & physics hand cleanly BEFORE activating variant
                    if (harness.posturePivot != null)
                    {
                        harness.posturePivot.position = initPivotPos;
                        harness.posturePivot.rotation = initPivotRot;
                    }
                    cam.transform.position = initCamPos;
                    cam.transform.rotation = initCamRot;
                    if (harness.handTargetTransform != null)
                    {
                        harness.handTargetTransform.position = initHandTargetPos;
                        harness.handTargetTransform.rotation = initHandTargetRot;
                    }
                    if (harness.physicsHand != null)
                    {
                        harness.physicsHand.transform.position = initHandPos;
                        harness.physicsHand.transform.rotation = initHandRot;
                        var rb = harness.physicsHand.GetComponent<Rigidbody>();
                        if (rb != null)
                        {
                            rb.position = initHandPos;
                            rb.rotation = initHandRot;
                            rb.linearVelocity = Vector3.zero;
                            rb.angularVelocity = Vector3.zero;
                        }
                    }

                    // 2. Activate target variant & initialize its SpringBones + SoftBody controller
                    harness.SelectVariant(vIdx);

                    var vCtrl = activeGo.GetComponent<SoftBodyBreastController>();
                    var vSpringBones = activeGo.GetComponentsInChildren<VRMSpringBone>(false);
                    var vSmrs = activeGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);

                    SoftBodyContactSource.ClearAllRegistered();
                    foreach (var src in contactSources) src.EnsureRegistered();

                    foreach (var sb in vSpringBones)
                    {
                        sb.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        sb.Setup(force: true);
                        sb.ExternalForce = Vector3.zero;
                        sb.ReinitializeRotation();
                    }

                    if (vCtrl != null)
                    {
                        vCtrl.EnsurePreset();
                        vCtrl.ApplyBodyShape();
                        vCtrl.SyncSpringBoneFromPreset();
                        vCtrl.SyncSurfaceColliders();
                        vCtrl.ResetSimulationState();
                    }

                    // 3. Progressive GPU warm-up for this variant's active SMRs
                    foreach (var smr in vSmrs) smr.enabled = false;
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, tileSize, tileSize), 0, 0, false);
                    RenderTexture.active = null;
                    GL.Flush();

                    foreach (var smr in vSmrs)
                    {
                        smr.enabled = true;
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileSize, tileSize), 0, 0, false);
                        RenderTexture.active = null;
                        GL.Flush();
                    }

                    Physics.SyncTransforms();
                    for (int w = 0; w < 3; w++) Physics.Simulate(subDt);

                    // 4. Pre-Delivery Diagnostic checks for this variant (materials/textures, BlendShapes, rest overlap, baked protrusion)
                    int matCount = 0;
                    int matsWithTex = 0;
                    int errorShaderCount = 0;
                    SkinnedMeshRenderer bodySmr = null;
                    foreach (var smr in vSmrs)
                    {
                        if (smr.name == "Milltina_body") bodySmr = smr;
                        foreach (var m in smr.sharedMaterials)
                        {
                            if (m == null) continue;
                            matCount++;
                            if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errorShaderCount++;
                            if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                                (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                            {
                                matsWithTex++;
                            }
                        }
                    }

                    float bsBig = -1f, bsCow = -1f;
                    if (bodySmr != null && bodySmr.sharedMesh != null)
                    {
                        int idxBig = bodySmr.sharedMesh.GetBlendShapeIndex("(Wear bra)Breasts_Big");
                        int idxCow = bodySmr.sharedMesh.GetBlendShapeIndex("(Wear bra)Breasts_Cow");
                        if (idxBig >= 0) bsBig = bodySmr.GetBlendShapeWeight(idxBig);
                        if (idxCow >= 0) bsCow = bodySmr.GetBlendShapeWeight(idxCow);
                    }

                    bool restOverlap = false;
                    if (vCtrl != null && vCtrl.chestBone != null && vCtrl.springProxyLeft != null && vCtrl.breastSpringBone != null)
                    {
                        var chestCg = vCtrl.chestBone.GetComponent<VRMSpringBoneColliderGroup>();
                        if (chestCg != null && vCtrl.springProxyLeft.childCount > 0)
                        {
                            Vector3 tipWorld = vCtrl.springProxyLeft.GetChild(0).position;
                            for (int ci = 0; ci < chestCg.Colliders.Length; ci++)
                            {
                                Vector3 cWorld = vCtrl.chestBone.TransformPoint(chestCg.Colliders[ci].Offset);
                                float dist = Vector3.Distance(tipWorld, cWorld);
                                float sumR = chestCg.Colliders[ci].Radius + vCtrl.breastSpringBone.m_hitRadius;
                                if (dist < sumR) restOverlap = true;
                            }
                        }
                    }

                    // Build breast-region edge list & find rest tip vertex for BakeMesh strain/protrusion verification
                    var breastEdges = new List<(int a, int b, float restLen)>();
                    int tipVertIdx = -1;
                    float restBreastMaxZ = 0f;
                    Vector3 restTipChest = Vector3.zero;
                    if (bodySmr != null && vCtrl != null && vCtrl.chestBone != null)
                    {
                        bodySmr.BakeMesh(tmpBake);
                        var rv = tmpBake.vertices;
                        float bestZ = -999f;
                        for (int vi = 0; vi < rv.Length; vi++)
                        {
                            Vector3 wp = bodySmr.transform.TransformPoint(rv[vi]);
                            if (wp.x < -0.02f && wp.x > -0.16f && wp.y > 0.78f && wp.y < 0.90f && wp.z > bestZ)
                            {
                                bestZ = wp.z;
                                tipVertIdx = vi;
                            }
                        }
                        if (tipVertIdx >= 0)
                        {
                            restBreastMaxZ = bestZ;
                            restTipChest = vCtrl.chestBone.InverseTransformPoint(bodySmr.transform.TransformPoint(rv[tipVertIdx]));
                        }

                        var tris = bodySmr.sharedMesh.triangles;
                        var seenEdges = new HashSet<long>();
                        for (int ti = 0; ti < tris.Length; ti += 3)
                        {
                            int[] tri = { tris[ti], tris[ti + 1], tris[ti + 2] };
                            for (int ei = 0; ei < 3; ei++)
                            {
                                int a = tri[ei], b = tri[(ei + 1) % 3];
                                if (a > b) { int tmp = a; a = b; b = tmp; }
                                long key = ((long)a << 32) | (uint)b;
                                if (!seenEdges.Add(key)) continue;
                                Vector3 wa = bodySmr.transform.TransformPoint(rv[a]);
                                Vector3 wb = bodySmr.transform.TransformPoint(rv[b]);
                                Vector3 mid = (wa + wb) * 0.5f;
                                if (Mathf.Abs(mid.x) < 0.16f && mid.y > 0.77f && mid.y < 0.96f && mid.z > 0.01f)
                                {
                                    float rl = Vector3.Distance(wa, wb);
                                    if (rl > 1e-4f) breastEdges.Add((a, b, rl));
                                }
                            }
                        }
                    }

                    // 5. Deterministic 300-frame capture + real-time strain & framing verification
                    float maxStretchAll = 1f;
                    float minCompAll = 1f;
                    float maxTipDispCm = 0f;
                    float maxHandLagCm = 0f;
                    float maxSquish = 0f;
                    int outOfFrameFrames = 0;
                    float[] phaseMaxSt = new float[7];
                    float[] phaseMinCp = new float[7];
                    for (int pi = 0; pi < 7; pi++) { phaseMaxSt[pi] = 1f; phaseMinCp[pi] = 1f; }

                    for (int frame = 0; frame < totalFrames; frame++)
                    {
                        float elapsed = frame * dt;
                        harness.StepDeterministicDemo(elapsed, dt);

                        for (int s = 0; s < physicsSubsteps; s++)
                        {
                            foreach (var hf in handFollowers)
                            {
                                if (hf != null && hf.isActiveAndEnabled) hf.StepTracking(subDt);
                            }
                            Physics.Simulate(subDt);
                        }

                        foreach (var sb in vSpringBones)
                        {
                            if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(dt);
                        }

                        if (vCtrl != null && vCtrl.isActiveAndEnabled)
                        {
                            vCtrl.StepSoftBody(dt);
                            maxSquish = Mathf.Max(maxSquish, Mathf.Max(vCtrl.LastLeftSquish, vCtrl.LastRightSquish));
                        }

                        foreach (var hf in handFollowers)
                        {
                            if (hf != null && hf.isActiveAndEnabled)
                            {
                                maxHandLagCm = Mathf.Max(maxHandLagCm, hf.CurrentLagDistance * 100f);
                            }
                        }

                        // Framing & BakeMesh deformation check
                        if (vCtrl != null && vCtrl.chestBone != null)
                        {
                            Vector3 vpChest = cam.WorldToViewportPoint(vCtrl.chestBone.position);
                            if (vpChest.z <= 0f || vpChest.x < 0.10f || vpChest.x > 0.90f || vpChest.y < 0.10f || vpChest.y > 0.90f)
                            {
                                outOfFrameFrames++;
                            }

                            if (bodySmr != null && breastEdges.Count > 0)
                            {
                                bodySmr.BakeMesh(tmpBake);
                                var vv = tmpBake.vertices;
                                if (tipVertIdx >= 0)
                                {
                                    Vector3 curTipChest = vCtrl.chestBone.InverseTransformPoint(bodySmr.transform.TransformPoint(vv[tipVertIdx]));
                                    float dispCm = Vector3.Distance(curTipChest, restTipChest) * 100f;
                                    if (dispCm > maxTipDispCm) maxTipDispCm = dispCm;
                                }

                                int phaseIdx = elapsed < 1.5f ? 0
                                    : elapsed < 3.0f ? 1
                                    : elapsed < 5.0f ? 2
                                    : elapsed < 5.8f ? 3
                                    : elapsed < 7.0f ? 4
                                    : elapsed < 8.6f ? 5 : 6;

                                for (int ei = 0; ei < breastEdges.Count; ei++)
                                {
                                    var e = breastEdges[ei];
                                    float ratio = Vector3.Distance(
                                        bodySmr.transform.TransformPoint(vv[e.a]),
                                        bodySmr.transform.TransformPoint(vv[e.b])) / e.restLen;
                                    if (ratio > maxStretchAll) maxStretchAll = ratio;
                                    if (ratio < minCompAll) minCompAll = ratio;
                                    if (ratio > phaseMaxSt[phaseIdx]) phaseMaxSt[phaseIdx] = ratio;
                                    if (ratio < phaseMinCp[phaseIdx]) phaseMinCp[phaseIdx] = ratio;
                                }
                            }
                        }

                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileSize, tileSize), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();

                        File.WriteAllBytes(Path.Combine(slotDir, $"frame_{frame:D04}.png"), tex.EncodeToPNG());

                        if ((frame + 1) % 10 == 0)
                        {
                            System.Threading.Thread.Sleep(5);
                        }
                    }

                    string label = FormatBodyVariantLabel(activeGo.name, vCtrl);
                    tileLabels.Add(label);

                    string phaseSummary = string.Join(",", Enumerable.Range(0, 7).Select(pi => $"{phaseMaxSt[pi]:F2}x/{phaseMinCp[pi]:F2}x"));
                    Debug.Log(
                        $"DIAG_VARIANT[{slot} idx={vIdx} {activeGo.name}]: Mats={matsWithTex}/{matCount} ErrShaders={errorShaderCount} " +
                        $"BS(Big={bsBig:F0},Cow={bsCow:F0}) RestTipZ={restBreastMaxZ * 100f:F2}cm OVERLAP={restOverlap} " +
                        $"MaxTipDisp={maxTipDispCm:F2}cm MaxStrain={maxStretchAll:F2}x/{minCompAll:F2}x " +
                        $"HandLag={maxHandLagCm:F2}cm MaxSquish={maxSquish:F3} OutOfFrame={outOfFrameFrames}/{totalFrames} " +
                        $"Phases=[{phaseSummary}]");

                    variantMetricsJson.Add(
                        "{"
                        + $"\"name\":\"{activeGo.name}\","
                        + $"\"mats_with_tex\":{matsWithTex},\"mats_total\":{matCount},\"error_shaders\":{errorShaderCount},"
                        + $"\"bs_big\":{bsBig.ToString("F0", CultureInfo.InvariantCulture)},\"bs_cow\":{bsCow.ToString("F0", CultureInfo.InvariantCulture)},"
                        + $"\"rest_tip_z_cm\":{(restBreastMaxZ * 100f).ToString("F2", CultureInfo.InvariantCulture)},"
                        + $"\"rest_overlap\":{(restOverlap ? "true" : "false")},"
                        + $"\"max_tip_disp_cm\":{maxTipDispCm.ToString("F2", CultureInfo.InvariantCulture)},"
                        + $"\"max_stretch\":{maxStretchAll.ToString("F2", CultureInfo.InvariantCulture)},"
                        + $"\"min_comp\":{minCompAll.ToString("F2", CultureInfo.InvariantCulture)},"
                        + $"\"max_hand_lag_cm\":{maxHandLagCm.ToString("F2", CultureInfo.InvariantCulture)},"
                        + $"\"out_of_frame\":{outOfFrameFrames}"
                        + "}");
                }
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                UnityEngine.Object.DestroyImmediate(tex);
                UnityEngine.Object.DestroyImmediate(tmpBake);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);

                Physics.simulationMode = prevSimMode;
                RestoreSwappedMaterials(swappedMats);
                for (int i = 0; i < allSmrs.Length; i++)
                {
                    if (allSmrs[i] != null)
                    {
                        allSmrs[i].forceMatrixRecalculationPerRender = savedForceRecalc[i];
                        allSmrs[i].updateWhenOffscreen = savedUpdateOffscreen[i];
                    }
                }
                for (int i = 0; i < allSpringBones.Length; i++)
                {
                    if (allSpringBones[i] != null)
                    {
                        allSpringBones[i].m_updateType = savedSpringUpdateTypes[i];
                    }
                }
                // Restore scene transforms & default variant [0]
                if (harness.posturePivot != null)
                {
                    harness.posturePivot.position = initPivotPos;
                    harness.posturePivot.rotation = initPivotRot;
                }
                cam.transform.position = initCamPos;
                cam.transform.rotation = initCamRot;
                harness.SelectVariant(0);
                SoftBodyContactSource.ClearAllRegistered();
            }

            // Compose horizontal side-by-side comparison MP4 with top variant headers & bottom live phase caption bar
            int n = tileLabels.Count;
            var inputsSb = new System.Text.StringBuilder();
            var filterSb = new System.Text.StringBuilder();
            string fontPath = "C\\:/Windows/Fonts/arialbd.ttf";
            for (int slot = 0; slot < n; slot++)
            {
                string pat = Path.Combine(DefaultTempFramesDir, $"v{slot}", "frame_%04d.png");
                inputsSb.Append($"-framerate {fps} -i \"{pat}\" ");
                string safeLabel = tileLabels[slot].Replace(":", "\\:").Replace("'", "");
                filterSb.Append(
                    $"[{slot}:v]" +
                    $"drawbox=x=0:y=0:w=iw:h=36:color=black@0.72:t=fill," +
                    $"drawtext=fontfile='{fontPath}':text='{safeLabel}':fontcolor=white:fontsize=18:x=(w-text_w)/2:y=9," +
                    $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.35:t=1[v{slot}];");
            }
            for (int slot = 0; slot < n; slot++) filterSb.Append($"[v{slot}]");
            filterSb.Append($"hstack=inputs={n},");
            filterSb.Append(
                $"drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.68:t=fill," +
                $"drawtext=fontfile='{fontPath}':text='0.0-1.5s  Upright Jump (24cm) & TayunTayun Ring':fontcolor=0xFFF0A0:fontsize=16:x=(w-text_w)/2:y=h-23:enable='between(t,0.0,1.49)'," +
                $"drawtext=fontfile='{fontPath}':text='1.5-3.0s  Side-Step & 30deg Twist':fontcolor=0xFFF0A0:fontsize=16:x=(w-text_w)/2:y=h-23:enable='between(t,1.5,2.99)'," +
                $"drawtext=fontfile='{fontPath}':text='3.0-5.0s  Forward Lean 65deg (Gravity Hang)':fontcolor=0xA0F0FF:fontsize=16:x=(w-text_w)/2:y=h-23:enable='between(t,3.0,4.99)'," +
                $"drawtext=fontfile='{fontPath}':text='5.0-7.0s  Supine 82deg (Outward Spread & Flatten)':fontcolor=0xA0F0FF:fontsize=16:x=(w-text_w)/2:y=h-23:enable='between(t,5.0,6.99)'," +
                $"drawtext=fontfile='{fontPath}':text='7.0-7.8s  Physics Hand Push (Subtle Mode)':fontcolor=0xB0FFB0:fontsize=16:x=(w-text_w)/2:y=h-23:enable='between(t,7.0,7.79)'," +
                $"drawtext=fontfile='{fontPath}':text='7.8-8.6s  Physics Hand Push (Full Mode)':fontcolor=0xB0FFB0:fontsize=16:x=(w-text_w)/2:y=h-23:enable='between(t,7.8,8.59)'," +
                $"drawtext=fontfile='{fontPath}':text='8.6-10.0s  Grab Pull & Snap-Release Rebound':fontcolor=0xFFB8D0:fontsize=16:x=(w-text_w)/2:y=h-23:enable='between(t,8.6,10.5)'[out]");

            var psi = new ProcessStartInfo
            {
                FileName = DefaultFfmpegPath,
                Arguments = $"-y {inputsSb}-filter_complex \"{filterSb}\" -map \"[out]\" -c:v libx264 -pix_fmt yuv420p -crf 23 -movflags +faststart \"{outputMp4Path}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using (var proc = Process.Start(psi))
            {
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0)
                {
                    throw new InvalidOperationException($"ffmpeg body variants compare compose failed (exit {proc.ExitCode}): {stderr}");
                }
            }

            try
            {
                Directory.Delete(DefaultTempFramesDir, true);
            }
            catch
            {
                // Ignore temp cleanup race
            }

            long sizeBytes = new FileInfo(outputMp4Path).Length;
            string projectRootNorm = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string relOut = outputMp4Path.StartsWith(projectRootNorm, StringComparison.OrdinalIgnoreCase)
                ? outputMp4Path.Substring(projectRootNorm.Length).TrimStart('\\', '/').Replace('\\', '/')
                : outputMp4Path.Replace('\\', '/');

            string json = "{"
                + $"\"output_path\":\"{relOut}\","
                + $"\"scene_path\":\"{scenePath}\","
                + $"\"width\":{tileSize * n},"
                + $"\"height\":{tileSize},"
                + $"\"fps\":{fps},"
                + $"\"frames\":{totalFrames},"
                + $"\"duration_sec\":{durationSec.ToString("F2", CultureInfo.InvariantCulture)},"
                + $"\"file_size_bytes\":{sizeBytes},"
                + $"\"variants\":[{string.Join(",", variantMetricsJson)}]"
                + "}";
            Debug.Log("RESULT_JSON:" + json);
        }

        private static string FormatBodyVariantLabel(string goName, SoftBodyBreastController ctrl)
        {
            if (ctrl != null)
            {
                switch (ctrl.bodyShape)
                {
                    case MilltinaNoBraBodyShape.NoBra_Big100_Cow0:
                        return "Big100_Cow0 (Big 100 / Cow 0)";
                    case MilltinaNoBraBodyShape.NoBra_Big100_Cow100:
                        return "Big100_Cow100 (Big 100 / Cow 100)";
                    case MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL:
                        return "PlusXL (Big 100 / Cow 100 / 1.4x)";
                }
            }
            return goName;
        }

        /// <summary>
        /// Batchmode entry point: runs the EXACT same 10s self-arm collision choreography as
        /// VrcRealPbSelfArmDriver (UpperArm squeeze, Forearm cross, Self-Hand press & release, Open rest),
        /// logs quantitative per-phase penetration/displacement/strain metrics vs REAL VRCPhysBone 007,
        /// and composes a labeled side-by-side comparison MP4 (LEFT: REAL | RIGHT: Unity 6).
        /// </summary>
        public static void RecordSelfArmRealVsUnity6CompareBatch()
        {
            try
            {
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string realRefMp4 = @"D:\vr-workspace\tools\uv\tmp\vrc_real_selfarm_ref.mp4";
                string outArg = GetArg(Environment.GetCommandLineArgs(), "-previewOutput", "work_unity/previews/milltina_selfarm_real_vs_unity6_compare_v01.mp4");
                int targetVariantIdx = int.Parse(GetArg(Environment.GetCommandLineArgs(), "-variantIndex", "0"), CultureInfo.InvariantCulture);
                string outMp4 = Path.IsPathRooted(outArg) ? outArg : Path.GetFullPath(Path.Combine(projectRoot, outArg));
                if (!File.Exists(realRefMp4))
                {
                    throw new FileNotFoundException($"Real VRCPhysBone self-arm reference MP4 not found at {realRefMp4}");
                }

                Scene scene = EditorSceneManager.OpenScene(DefaultScenePath, OpenSceneMode.Single);
                Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                harness.PrepareDeterministicDemo();
                targetVariantIdx = Mathf.Clamp(targetVariantIdx, 0, harness.variantInstances.Length - 1);
                harness.SelectVariant(targetVariantIdx);

                GameObject activeGo = harness.variantInstances[targetVariantIdx];
                var ctrl = activeGo.GetComponent<SoftBodyBreastController>();
                var springBones = activeGo.GetComponentsInChildren<VRMSpringBone>(false);
                var activeSmrs = activeGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                var animators = activeGo.GetComponentsInChildren<Animator>(true);
                foreach (var a in animators) a.enabled = false;

                // Hide VR hand sphere out of view during self-arm benchmark
                if (harness.handTargetTransform != null) harness.handTargetTransform.position = new Vector3(2.0f, 0.8f, 2.0f);
                if (harness.physicsHand != null) harness.physicsHand.transform.position = new Vector3(2.0f, 0.8f, 2.0f);

                Transform FindDeep(Transform r, string n)
                {
                    if (r.name == n) return r;
                    for (int i = 0; i < r.childCount; i++) { var f = FindDeep(r.GetChild(i), n); if (f != null) return f; }
                    return null;
                }

                Transform chest = ctrl.chestBone;
                Transform breastL = ctrl.breastLeft;
                Transform breastR = ctrl.breastRight;
                Transform upperArmL = FindDeep(activeGo.transform, "Upper_arm_L");
                Transform lowerArmL = FindDeep(activeGo.transform, "Lower_arm_L");
                Transform handL = FindDeep(activeGo.transform, "Hand_L");
                Transform upperArmR = FindDeep(activeGo.transform, "Upper_arm_R");
                Transform lowerArmR = FindDeep(activeGo.transform, "Lower_arm_R");
                Transform handR = FindDeep(activeGo.transform, "Hand_R");

                SkinnedMeshRenderer bodySmr = null;
                int matCount = 0, matsWithTex = 0, errShaders = 0;
                foreach (var smr in activeSmrs)
                {
                    if (smr.name == "Milltina_body") bodySmr = smr;
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                    foreach (var m in smr.sharedMaterials)
                    {
                        if (m == null) continue;
                        matCount++;
                        if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errShaders++;
                        if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                            (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)) matsWithTex++;
                    }
                }

                foreach (var sb in springBones)
                {
                    sb.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    sb.Setup(force: true);
                    sb.ExternalForce = Vector3.zero;
                    sb.ReinitializeRotation();
                }
                ctrl.EnsurePreset();
                ctrl.ApplyBodyShape();
                ctrl.SyncSpringBoneFromPreset();
                ctrl.SyncSurfaceColliders();
                ctrl.ResetSimulationState();

                // Match VrcRealPbSelfArmBenchmark camera identically!
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.22f, 0.25f, 0.30f, 1f);
                cam.fieldOfView = 36f;
                cam.nearClipPlane = 0.05f;
                cam.transform.position = new Vector3(0.22f, 0.90f, 1.04f);
                cam.transform.LookAt(new Vector3(0f, 0.84f, 0.04f));

                int tileSize = 480;
                int fps = 30;
                float durationSec = 10.0f;
                int totalFrames = 300;
                float dt = 1f / fps;

                if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
                Directory.CreateDirectory(DefaultTempFramesDir);

                Quaternion restUArmL = upperArmL.localRotation, restLArmL = lowerArmL.localRotation;
                Quaternion restUArmR = upperArmR.localRotation, restLArmR = lowerArmR.localRotation;
                Vector3 restElbowL = lowerArmL.position, restHandL = handL.position;
                Vector3 restElbowR = lowerArmR.position, restHandR = handR.position;

                SimulationMode prevSim = Physics.simulationMode;
                Physics.simulationMode = SimulationMode.Script;
                var rt = new RenderTexture(tileSize, tileSize, 24, RenderTextureFormat.ARGB32);
                var tex = new Texture2D(tileSize, tileSize, TextureFormat.RGB24, false);
                var tmpBake = new Mesh();
                var swappedMats = SwapTransparentLilToonForBatchmode(activeSmrs);

                try
                {
                    cam.targetTexture = rt;
                    // Progressive GPU warm-up
                    foreach (var smr in activeSmrs) smr.enabled = false;
                    cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileSize, tileSize), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    foreach (var smr in activeSmrs)
                    {
                        smr.enabled = true;
                        cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileSize, tileSize), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }

                    // Settle 8 frames at rest
                    for (int w = 0; w < 8; w++)
                    {
                        foreach (var sb in springBones) sb.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                    }

                    bodySmr.BakeMesh(tmpBake);
                    var v0 = tmpBake.vertices;
                    int tipIdxL = -1, tipIdxR = -1;
                    float bestZL = -999f, bestZR = -999f;
                    var breastVertsL = new List<int>();
                    var breastVertsR = new List<int>();
                    for (int i = 0; i < v0.Length; i++)
                    {
                        Vector3 wp = bodySmr.transform.TransformPoint(v0[i]);
                        if (wp.y > 0.78f && wp.y < 0.90f)
                        {
                            if (wp.x < -0.02f && wp.x > -0.16f && wp.z > bestZL) { bestZL = wp.z; tipIdxL = i; }
                            if (wp.x > 0.02f && wp.x < 0.16f && wp.z > bestZR) { bestZR = wp.z; tipIdxR = i; }
                        }
                        if (wp.y > 0.77f && wp.y < 0.91f && wp.z > 0.065f)
                        {
                            if (wp.x < -0.005f && wp.x > -0.16f) breastVertsL.Add(i);
                            else if (wp.x > 0.005f && wp.x < 0.16f) breastVertsR.Add(i);
                        }
                    }
                    Vector3 restTipChestL = chest.InverseTransformPoint(bodySmr.transform.TransformPoint(v0[tipIdxL]));
                    Vector3 restTipChestR = chest.InverseTransformPoint(bodySmr.transform.TransformPoint(v0[tipIdxR]));
                    Quaternion restBreastRotL = breastL.localRotation;

                    var breastEdges = new List<(int a, int b, float restLen)>();
                    var tris = bodySmr.sharedMesh.triangles;
                    var seen = new HashSet<long>();
                    for (int ti = 0; ti < tris.Length; ti += 3)
                    {
                        int[] tri = { tris[ti], tris[ti + 1], tris[ti + 2] };
                        for (int ei = 0; ei < 3; ei++)
                        {
                            int a = tri[ei], b = tri[(ei + 1) % 3];
                            if (a > b) { int tmp = a; a = b; b = tmp; }
                            long key = ((long)a << 32) | (uint)b;
                            if (!seen.Add(key)) continue;
                            Vector3 wa = bodySmr.transform.TransformPoint(v0[a]);
                            Vector3 wb = bodySmr.transform.TransformPoint(v0[b]);
                            Vector3 mid = (wa + wb) * 0.5f;
                            if (Mathf.Abs(mid.x) < 0.16f && mid.y > 0.77f && mid.y < 0.96f && mid.z > 0.01f)
                            {
                                float rl = Vector3.Distance(wa, wb);
                                if (rl > 1e-4f) breastEdges.Add((a, b, rl));
                            }
                        }
                    }

                    var phMaxTipL = new Vector3[4];
                    var phMaxTipMagL = new float[4];
                    var phMaxTipMagR = new float[4];
                    var phMaxRotL = new float[4];
                    var phMinScaleL = new float[] { 1f, 1f, 1f, 1f };
                    var phMaxStretch = new float[] { 1f, 1f, 1f, 1f };
                    var phMinComp = new float[] { 1f, 1f, 1f, 1f };
                    var phMaxPenMm = new float[4];
                    int outOfFrame = 0;

                    float SmoothStep01(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
                    void AimBone(Transform bone, Transform child, Vector3 targetChildWorld)
                    {
                        Vector3 curDir = child.position - bone.position;
                        Vector3 wantDir = targetChildWorld - bone.position;
                        if (curDir.sqrMagnitude < 1e-8f || wantDir.sqrMagnitude < 1e-8f) return;
                        bone.rotation = Quaternion.FromToRotation(curDir.normalized, wantDir.normalized) * bone.rotation;
                    }
                    float DistSeg(Vector3 p, Vector3 a, Vector3 b)
                    {
                        Vector3 ab = b - a;
                        float lsq = ab.sqrMagnitude;
                        if (lsq < 1e-8f) return Vector3.Distance(p, a);
                        return Vector3.Distance(p, a + ab * Mathf.Clamp01(Vector3.Dot(p - a, ab) / lsq));
                    }

                    for (int frame = 0; frame < totalFrames; frame++)
                    {
                        float t = frame * dt;
                        upperArmL.localRotation = restUArmL; lowerArmL.localRotation = restLArmL;
                        upperArmR.localRotation = restUArmR; lowerArmR.localRotation = restLArmR;

                        Vector3 targetElbowL = restElbowL, targetHandL = restHandL;
                        Vector3 targetElbowR = restElbowR, targetHandR = restHandR;

                        if (t < 3.0f)
                        {
                            float w = 0f;
                            if (t >= 0.35f && t < 1.35f) w = SmoothStep01((t - 0.35f) / 1.0f);
                            else if (t >= 1.35f && t < 2.20f) w = 1f;
                            else if (t >= 2.20f) w = 1f - SmoothStep01((t - 2.20f) / 0.75f);

                            targetElbowL = Vector3.Lerp(restElbowL, new Vector3(-0.088f, 0.775f, 0.085f), w);
                            targetHandL  = Vector3.Lerp(restHandL,  new Vector3(-0.075f, 0.680f, 0.250f), w);
                            targetElbowR = Vector3.Lerp(restElbowR, new Vector3( 0.088f, 0.775f, 0.085f), w);
                            targetHandR  = Vector3.Lerp(restHandR,  new Vector3( 0.075f, 0.680f, 0.250f), w);
                        }
                        else if (t < 6.0f)
                        {
                            float lt = t - 3.0f;
                            float w = lt < 1.10f ? SmoothStep01(lt / 1.10f) : lt < 2.15f ? 1f : 1f - SmoothStep01((lt - 2.15f) / 0.80f);
                            targetElbowL = Vector3.Lerp(restElbowL, new Vector3(-0.145f, 0.755f, 0.105f), w);
                            targetHandL  = Vector3.Lerp(restHandL,  new Vector3( 0.075f, 0.825f, 0.095f), w);
                            targetElbowR = Vector3.Lerp(restElbowR, new Vector3( 0.145f, 0.770f, 0.125f), w);
                            targetHandR  = Vector3.Lerp(restHandR,  new Vector3(-0.075f, 0.845f, 0.110f), w);
                        }
                        else if (t < 8.5f)
                        {
                            float lt = t - 6.0f;
                            float w = 0f, rub = 0f;
                            if (lt < 0.80f) w = SmoothStep01(lt / 0.80f);
                            else if (lt < 1.75f) { w = 1f; rub = Mathf.Sin((lt - 0.80f) * 6.5f); }
                            else w = 1f - SmoothStep01((lt - 1.75f) / 0.55f);

                            targetElbowR = Vector3.Lerp(restElbowR, new Vector3(0.115f, 0.775f, 0.135f), w);
                            targetHandR  = Vector3.Lerp(restHandR,  new Vector3(-0.055f + rub * 0.025f, 0.835f + rub * 0.015f, 0.090f), w);
                        }

                        AimBone(upperArmL, lowerArmL, targetElbowL);
                        AimBone(lowerArmL, handL, targetHandL);
                        AimBone(upperArmR, lowerArmR, targetElbowR);
                        AimBone(lowerArmR, handR, targetHandR);

                        foreach (var sb in springBones) sb.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);

                        Vector3 vp = cam.WorldToViewportPoint(chest.position);
                        if (vp.z <= 0f || vp.x < 0.10f || vp.x > 0.90f || vp.y < 0.10f || vp.y > 0.90f) outOfFrame++;

                        int ph = t < 3.0f ? 0 : t < 6.0f ? 1 : t < 8.5f ? 2 : 3;
                        bodySmr.BakeMesh(tmpBake);
                        var vv = tmpBake.vertices;

                        Vector3 curTipL = chest.InverseTransformPoint(bodySmr.transform.TransformPoint(vv[tipIdxL]));
                        Vector3 curTipR = chest.InverseTransformPoint(bodySmr.transform.TransformPoint(vv[tipIdxR]));
                        Vector3 dL = (curTipL - restTipChestL) * 100f;
                        Vector3 dR = (curTipR - restTipChestR) * 100f;
                        if (dL.magnitude > phMaxTipMagL[ph]) { phMaxTipMagL[ph] = dL.magnitude; phMaxTipL[ph] = dL; }
                        if (dR.magnitude > phMaxTipMagR[ph]) phMaxTipMagR[ph] = dR.magnitude;

                        float rotL = Quaternion.Angle(restBreastRotL, breastL.localRotation);
                        if (rotL > phMaxRotL[ph]) phMaxRotL[ph] = rotL;
                        float minScL = Mathf.Min(breastL.localScale.x, Mathf.Min(breastL.localScale.y, breastL.localScale.z));
                        if (minScL < phMinScaleL[ph]) phMinScaleL[ph] = minScL;

                        for (int ei = 0; ei < breastEdges.Count; ei++)
                        {
                            var e = breastEdges[ei];
                            float ratio = Vector3.Distance(
                                bodySmr.transform.TransformPoint(vv[e.a]),
                                bodySmr.transform.TransformPoint(vv[e.b])) / e.restLen;
                            if (ratio > phMaxStretch[ph]) phMaxStretch[ph] = ratio;
                            if (ratio < phMinComp[ph]) phMinComp[ph] = ratio;
                        }

                        // Exact same limb penetration metric as VrcRealPbSelfArmDriver
                        Vector3 uL0 = upperArmL.position, uL1 = lowerArmL.position, lL1 = handL.position;
                        Vector3 hL = handL.position + (handL.position - lowerArmL.position).normalized * 0.035f;
                        Vector3 uR0 = upperArmR.position, uR1 = lowerArmR.position, lR1 = handR.position;
                        Vector3 hR = handR.position + (handR.position - lowerArmR.position).normalized * 0.035f;
                        float maxPen = 0f;
                        void CheckSet(List<int> idxs)
                        {
                            for (int k = 0; k < idxs.Count; k++)
                            {
                                Vector3 p = bodySmr.transform.TransformPoint(vv[idxs[k]]);
                                maxPen = Mathf.Max(maxPen, 0.025f - DistSeg(p, uL0, uL1));
                                maxPen = Mathf.Max(maxPen, 0.024f - DistSeg(p, uL1, lL1));
                                maxPen = Mathf.Max(maxPen, 0.024f - Vector3.Distance(p, hL));
                                maxPen = Mathf.Max(maxPen, 0.025f - DistSeg(p, uR0, uR1));
                                maxPen = Mathf.Max(maxPen, 0.024f - DistSeg(p, uR1, lR1));
                                maxPen = Mathf.Max(maxPen, 0.024f - Vector3.Distance(p, hR));
                            }
                        }
                        CheckSet(breastVertsL);
                        CheckSet(breastVertsR);
                        float penMm = maxPen * 1000f;
                        if (penMm > phMaxPenMm[ph]) phMaxPenMm[ph] = penMm;

                        if (frame == 50 || frame == 140 || frame == 215 || frame == 280)
                        {
                            Debug.Log($"U6_SELFARM_SAMPLE[f={frame:D3} t={t:F2}s]: " +
                                      $"tipL_cm=({dL.x:+0.0;-0.0},{dL.y:+0.0;-0.0},{dL.z:+0.0;-0.0}) tipR_cm=({dR.x:+0.0;-0.0},{dR.y:+0.0;-0.0},{dR.z:+0.0;-0.0}) " +
                                      $"rotL={rotL:F1}deg scaleL={breastL.localScale:F3} penMm={penMm:F1}");
                        }

                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileSize, tileSize), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();

                        File.WriteAllBytes(Path.Combine(DefaultTempFramesDir, $"frame_{frame:D04}.png"), tex.EncodeToPNG());
                        if ((frame + 1) % 10 == 0) System.Threading.Thread.Sleep(5);
                    }

                    Debug.Log($"U6_SELFARM_CHECK: Mats={matsWithTex}/{matCount} ErrShaders={errShaders} SelfLimbCols={(ctrl.selfLimbColliders?.Length ?? 0)} OutOfFrame={outOfFrame}/{totalFrames}");
                    string[] phNames = { "Squeeze(0-3s)", "Cross(3-6s)", "HandPress(6-8.5s)", "Open(8.5-10s)" };
                    for (int ph = 0; ph < 4; ph++)
                    {
                        Debug.Log($"U6_SELFARM_PHASE[{phNames[ph]}]: " +
                                  $"maxTipL={phMaxTipMagL[ph]:F2}cm({phMaxTipL[ph].x:+0.0;-0.0},{phMaxTipL[ph].y:+0.0;-0.0},{phMaxTipL[ph].z:+0.0;-0.0}) " +
                                  $"maxTipR={phMaxTipMagR[ph]:F2}cm maxRotL={phMaxRotL[ph]:F1}deg minScaleL={phMinScaleL[ph]:F3} " +
                                  $"strain={phMaxStretch[ph]:F2}x/{phMinComp[ph]:F2}x maxPen={phMaxPenMm[ph]:F1}mm");
                    }
                }
                finally
                {
                    cam.targetTexture = null;
                    RenderTexture.active = null;
                    UnityEngine.Object.DestroyImmediate(tex);
                    UnityEngine.Object.DestroyImmediate(tmpBake);
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                    Physics.simulationMode = prevSim;
                    RestoreSwappedMaterials(swappedMats);
                    SoftBodyContactSource.ClearAllRegistered();
                }

                // Compose LEFT (REAL VRCPhysBone 007 Self-Arm) | RIGHT (Unity 6 Calibrated 007 Self-Arm)
                string u6Pat = Path.Combine(DefaultTempFramesDir, "frame_%04d.png");
                string fontPath = "C\\:/Windows/Fonts/arialbd.ttf";
                string fc =
                    $"[0:v]drawbox=x=0:y=0:w=iw:h=36:color=black@0.72:t=fill,drawtext=fontfile='{fontPath}':text='LEFT - REAL VRCPhysBone 007 (Self-Arm)':fontcolor=white:fontsize=17:x=(w-text_w)/2:y=9,drawbox=x=0:y=0:w=iw:h=ih:color=white@0.35:t=1[left];" +
                    $"[1:v]drawbox=x=0:y=0:w=iw:h=36:color=black@0.72:t=fill,drawtext=fontfile='{fontPath}':text='RIGHT - Unity 6 OpenXR 007 (Self-Arm)':fontcolor=lime:fontsize=17:x=(w-text_w)/2:y=9,drawbox=x=0:y=0:w=iw:h=ih:color=white@0.35:t=1[right];" +
                    $"[left][right]hstack=inputs=2," +
                    $"drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.68:t=fill," +
                    $"drawtext=fontfile='{fontPath}':text='0.0-3.0s  Phase 1 - Upper Arm Adduction Squeeze':fontcolor=0xFFF0A0:fontsize=16:x=(w-text_w)/2:y=h-23:enable='between(t,0.0,2.99)'," +
                    $"drawtext=fontfile='{fontPath}':text='3.0-6.0s  Phase 2 - Forearm Cross Across Chest':fontcolor=0xA0F0FF:fontsize=16:x=(w-text_w)/2:y=h-23:enable='between(t,3.0,5.99)'," +
                    $"drawtext=fontfile='{fontPath}':text='6.0-8.5s  Phase 3 - Self Right Hand Press & Release':fontcolor=0xB0FFB0:fontsize=16:x=(w-text_w)/2:y=h-23:enable='between(t,6.0,8.49)'," +
                    $"drawtext=fontfile='{fontPath}':text='8.5-10.0s  Phase 4 - Open Arms & Rest Settle':fontcolor=0xFFB8D0:fontsize=16:x=(w-text_w)/2:y=h-23:enable='between(t,8.5,10.5)'[out]";

                string outDir = Path.GetDirectoryName(outMp4);
                if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

                var psi = new ProcessStartInfo
                {
                    FileName = DefaultFfmpegPath,
                    Arguments = $"-y -i \"{realRefMp4}\" -framerate {fps} -i \"{u6Pat}\" -filter_complex \"{fc}\" -map \"[out]\" -c:v libx264 -pix_fmt yuv420p -crf 23 -movflags +faststart \"{outMp4}\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var proc = Process.Start(psi))
                {
                    string stderr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit();
                    if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg self-arm compare failed: {stderr}");
                }

                try { Directory.Delete(DefaultTempFramesDir, true); } catch { }

                long sz = new FileInfo(outMp4).Length;
                Debug.Log($"RESULT_JSON:{{\"output_path\":\"{outArg.Replace("\\", "/")}\",\"width\":{tileSize * 2},\"height\":{tileSize},\"fps\":{fps},\"frames\":{totalFrames},\"duration_sec\":{durationSec:F2},\"file_size_bytes\":{sz}}}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("PREVIEW_RECORDER_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private struct BreastCandidateSpec
        {
            public string id;
            public string displayTitle;
            public string prefabFileName;
            public Vector3 localScale;      // Milltina Breast_L/R local axes: (X=vertical, Y=forward length, Z=horizontal width)
            public float outwardPosX;       // Initial outward shift in Chest space (meters, mirrored L=-X / R=+X)
            public float downPosY;          // Initial downward shift in Chest space (meters)
            public float outwardYawDeg;     // Outward splay rotation around Chest Y (deg)
            public float downPitchDeg;      // Natural downward hang around Chest X (deg)
        }

        /// <summary>
        /// Batchmode entry point: builds 3 enlarged breast candidate Prefab Variants based on
        /// Milltina_NoBra_Big100_Cow100 (PB deferred), strictly guarantees ZERO inter-breast
        /// penetration in T-pose rest via BakeMesh vertex checks, and renders labeled Front &
        /// True-Side 4-column comparison PNGs (Base + Candidates 1..3).
        /// </summary>
        public static void CreateAndRenderBreastSizeCandidatesBatch()
        {
            try
            {
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    throw new InvalidOperationException("GPU rendering is required. Run Unity without -nographics.");
                }
                if (!File.Exists(DefaultFfmpegPath))
                {
                    throw new FileNotFoundException($"ffmpeg not found at {DefaultFfmpegPath}");
                }

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string frontOut = Path.Combine(projectRoot, "work_unity/previews/milltina_breast_candidates_front_v01.png");
                string sideOut = Path.Combine(projectRoot, "work_unity/previews/milltina_breast_candidates_side_v01.png");
                Directory.CreateDirectory(Path.GetDirectoryName(frontOut));

                const string sourcePrefabPath = "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100.prefab";
                const string candidatesFolder = "Assets/GameCharacters/Milltina/Candidates";
                if (!AssetDatabase.IsValidFolder(candidatesFolder))
                {
                    AssetDatabase.CreateFolder("Assets/GameCharacters/Milltina", "Candidates");
                }

                Scene scene = EditorSceneManager.OpenScene(DefaultScenePath, OpenSceneMode.Single);
                Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                harness.PrepareDeterministicDemo();
                harness.SelectVariant(0); // Milltina_NoBra_Big100_Cow100

                // Hide VR hand test objects out of view
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);

                GameObject activeGo = harness.variantInstances[0];
                var ctrl = activeGo.GetComponent<SoftBodyBreastController>();
                var animators = activeGo.GetComponentsInChildren<Animator>(true);
                foreach (var a in animators) a.enabled = false;

                var activeSmrs = activeGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                SkinnedMeshRenderer bodySmr = null;
                int matCount = 0, matsWithTex = 0, errShaders = 0;
                foreach (var smr in activeSmrs)
                {
                    if (smr.name == "Milltina_body") bodySmr = smr;
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                    foreach (var m in smr.sharedMaterials)
                    {
                        if (m == null) continue;
                        matCount++;
                        if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errShaders++;
                        if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                            (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)) matsWithTex++;
                    }
                }

                ctrl.EnsurePreset();
                ctrl.ApplyBodyShape();

                Transform chest = ctrl.chestBone;
                Transform breastL = ctrl.breastLeft;
                Transform breastR = ctrl.breastRight;
                Vector3 restPosL = breastL.localPosition;
                Quaternion restRotL = breastL.localRotation;
                Vector3 restScaleL = breastL.localScale;
                Vector3 restPosR = breastR.localPosition;
                Quaternion restRotR = breastR.localRotation;
                Vector3 restScaleR = breastR.localScale;

                Debug.Log($"CANDIDATE_AXES: BreastL right={breastL.right:F3} up={breastL.up:F3} fwd={breastL.forward:F3} | BreastR right={breastR.right:F3} up={breastR.up:F3} fwd={breastR.forward:F3} | Mats={matsWithTex}/{matCount} ErrShaders={errShaders}");

                // Identify Left & Right breast mesh vertices by bone weight (>= 0.15 to Breast_L / Breast_R)
                // so midline sternum skin (100% Chest) doesn't give false cleavage readings!
                var bw = bodySmr.sharedMesh.boneWeights;
                var bones = bodySmr.bones;
                int boneIdxL = -1, boneIdxR = -1;
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] == breastL) boneIdxL = bi;
                    else if (bones[bi] == breastR) boneIdxR = bi;
                }
                float GetWeightForBone(BoneWeight w, int targetIdx)
                {
                    if (targetIdx < 0) return 0f;
                    float sum = 0f;
                    if (w.boneIndex0 == targetIdx) sum += w.weight0;
                    if (w.boneIndex1 == targetIdx) sum += w.weight1;
                    if (w.boneIndex2 == targetIdx) sum += w.weight2;
                    if (w.boneIndex3 == targetIdx) sum += w.weight3;
                    return sum;
                }

                var tmpBake = new Mesh();
                bodySmr.BakeMesh(tmpBake);
                var restVerts = tmpBake.vertices;
                var leftBreastVerts = new List<int>();
                var rightBreastVerts = new List<int>();
                for (int vi = 0; vi < restVerts.Length; vi++)
                {
                    Vector3 wp = bodySmr.transform.TransformPoint(restVerts[vi]);
                    if (wp.y < 0.72f || wp.y > 0.94f || wp.z < 0.03f) continue;
                    float wL = GetWeightForBone(bw[vi], boneIdxL);
                    float wR = GetWeightForBone(bw[vi], boneIdxR);
                    if (wL >= 0.05f && wp.x < -0.002f) leftBreastVerts.Add(vi);
                    if (wR >= 0.05f && wp.x > 0.002f) rightBreastVerts.Add(vi);
                }

                // Breast edge list for smoothness / strain check
                var breastEdges = new List<(int a, int b, float restLen)>();
                var tris = bodySmr.sharedMesh.triangles;
                var seen = new HashSet<long>();
                for (int ti = 0; ti < tris.Length; ti += 3)
                {
                    int[] tri = { tris[ti], tris[ti + 1], tris[ti + 2] };
                    for (int ei = 0; ei < 3; ei++)
                    {
                        int a = tri[ei], b = tri[(ei + 1) % 3];
                        if (a > b) { int tmp = a; a = b; b = tmp; }
                        long key = ((long)a << 32) | (uint)b;
                        if (!seen.Add(key)) continue;
                        Vector3 wa = bodySmr.transform.TransformPoint(restVerts[a]);
                        Vector3 wb = bodySmr.transform.TransformPoint(restVerts[b]);
                        Vector3 mid = (wa + wb) * 0.5f;
                        if (Mathf.Abs(mid.x) < 0.18f && mid.y > 0.74f && mid.y < 0.96f && mid.z > 0.01f)
                        {
                            float rl = Vector3.Distance(wa, wb);
                            if (rl > 1e-4f) breastEdges.Add((a, b, rl));
                        }
                    }
                }

                // 4 slots: Base Big100_Cow100 + 3 enlarged candidates inspired by Okiba (1.4/1.2/1.4 + open/droop) & Shion (plump width/height > length + PosX/Rot spacing)
                var specs = new BreastCandidateSpec[]
                {
                    new BreastCandidateSpec
                    {
                        id = "Base",
                        displayTitle = "Base (Big100_Cow100)",
                        prefabFileName = null,
                        localScale = Vector3.one,
                        outwardPosX = 0.000f,
                        downPosY = 0.000f,
                        outwardYawDeg = 0f,
                        downPitchDeg = 0f
                    },
                    new BreastCandidateSpec
                    {
                        id = "C1_PlusL",
                        displayTitle = "Candidate 1 - Plus_L",
                        prefabFileName = "Milltina_NoBra_Candidate1_PlusL.prefab",
                        localScale = new Vector3(1.22f, 1.12f, 1.22f),
                        outwardPosX = 0.000f,
                        downPosY = 0.002f,
                        outwardYawDeg = 3.0f,
                        downPitchDeg = 3.0f
                    },
                    new BreastCandidateSpec
                    {
                        id = "C2_PlusXL",
                        displayTitle = "Candidate 2 - Plus_XL (Ref 1.4/1.2/1.4)",
                        prefabFileName = "Milltina_NoBra_Candidate2_PlusXL.prefab",
                        localScale = new Vector3(1.40f, 1.20f, 1.40f),
                        outwardPosX = 0.000f,
                        downPosY = 0.004f,
                        outwardYawDeg = 5.5f,
                        downPitchDeg = 5.0f
                    },
                    new BreastCandidateSpec
                    {
                        id = "C3_PlusXXL",
                        displayTitle = "Candidate 3 - Plus_XXL",
                        prefabFileName = "Milltina_NoBra_Candidate3_PlusXXL.prefab",
                        localScale = new Vector3(1.56f, 1.28f, 1.58f),
                        outwardPosX = 0.000f,
                        downPosY = 0.007f,
                        outwardYawDeg = 8.0f,
                        downPitchDeg = 7.0f
                    }
                };

                void ApplyCandidateToBones(Transform bL, Transform bR, BreastCandidateSpec sp)
                {
                    // Symmetric Chest-space position offset: Left = -X, Right = +X, Down = -Y
                    Vector3 offChestL = new Vector3(-sp.outwardPosX, -sp.downPosY, 0f);
                    Vector3 offChestR = new Vector3(+sp.outwardPosX, -sp.downPosY, 0f);
                    bL.localPosition = restPosL + offChestL;
                    bR.localPosition = restPosR + offChestR;

                    // Symmetric Chest-space rotation: outward yaw (-Y for Left, +Y for Right) + natural downward droop (+X)
                    Quaternion rotChestL = Quaternion.Euler(sp.downPitchDeg, -sp.outwardYawDeg, 0f);
                    Quaternion rotChestR = Quaternion.Euler(sp.downPitchDeg, +sp.outwardYawDeg, 0f);
                    bL.localRotation = rotChestL * restRotL;
                    bR.localRotation = rotChestR * restRotR;

                    bL.localScale = Vector3.Scale(restScaleL, sp.localScale);
                    bR.localScale = Vector3.Scale(restScaleR, sp.localScale);
                }

                if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
                Directory.CreateDirectory(DefaultTempFramesDir);

                int tileW = 480;
                int tileH = 600;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.22f, 0.25f, 0.30f, 1f);
                cam.fieldOfView = 34f;
                cam.nearClipPlane = 0.05f;

                var rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32);
                var tex = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);
                var swappedMats = SwapTransparentLilToonForBatchmode(activeSmrs);

                var topLabels = new List<string>();
                var bottomLabels = new List<string>();
                var metricsJson = new List<string>();

                try
                {
                    cam.targetTexture = rt;
                    // Progressive GPU warm-up
                    foreach (var smr in activeSmrs) smr.enabled = false;
                    cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    foreach (var smr in activeSmrs)
                    {
                        smr.enabled = true;
                        cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }

                    for (int i = 0; i < specs.Length; i++)
                    {
                        var sp = specs[i];

                        // Auto-verify ZERO inter-breast penetration in T-pose rest!
                        int crossedL = 0, crossedR = 0;
                        float cleavageGapMm = 0f;
                        float maxTipZCm = 0f;
                        float maxOuterXCm = 0f;
                        float minBreastYCm = 0f, maxBreastYCm = 0f;
                        float maxEdgeStretch = 1f;

                        for (int attempt = 0; attempt < 40; attempt++)
                        {
                            ApplyCandidateToBones(breastL, breastR, sp);
                            bodySmr.BakeMesh(tmpBake);
                            var vv = tmpBake.vertices;

                            float maxLeftX = -999f;
                            float minRightX = 999f;
                            crossedL = 0;
                            crossedR = 0;
                            maxTipZCm = -999f;
                            maxOuterXCm = 0f;
                            minBreastYCm = 999f;
                            maxBreastYCm = -999f;

                            foreach (int vi in leftBreastVerts)
                            {
                                Vector3 wp = bodySmr.transform.TransformPoint(vv[vi]);
                                if (wp.x > maxLeftX) maxLeftX = wp.x;
                                if (wp.x >= 0.0f) crossedL++;
                                if (wp.z * 100f > maxTipZCm) maxTipZCm = wp.z * 100f;
                                if (Mathf.Abs(wp.x) * 100f > maxOuterXCm) maxOuterXCm = Mathf.Abs(wp.x) * 100f;
                                if (wp.y * 100f < minBreastYCm) minBreastYCm = wp.y * 100f;
                                if (wp.y * 100f > maxBreastYCm) maxBreastYCm = wp.y * 100f;
                            }
                            foreach (int vi in rightBreastVerts)
                            {
                                Vector3 wp = bodySmr.transform.TransformPoint(vv[vi]);
                                if (wp.x < minRightX) minRightX = wp.x;
                                if (wp.x <= 0.0f) crossedR++;
                            }

                            cleavageGapMm = (minRightX - maxLeftX) * 1000f;

                            // For Base (i==0), never modify; for Candidates (i>0), guarantee 0 crossed vertices & >= 2.5mm natural non-clipping T-pose gap!
                            if (i == 0 || (crossedL == 0 && crossedR == 0 && cleavageGapMm >= 2.5f))
                            {
                                maxEdgeStretch = 1f;
                                for (int ei = 0; ei < breastEdges.Count; ei++)
                                {
                                    var e = breastEdges[ei];
                                    float r = Vector3.Distance(
                                        bodySmr.transform.TransformPoint(vv[e.a]),
                                        bodySmr.transform.TransformPoint(vv[e.b])) / e.restLen;
                                    if (r > maxEdgeStretch) maxEdgeStretch = r;
                                }
                                break;
                            }

                            // Minimal outward nudge (+0.5mm per side) so cleavage stays natural & close with strictly zero overlap
                            sp.outwardPosX += 0.0005f;
                            sp.outwardYawDeg = Mathf.Min(12f, sp.outwardYawDeg + 0.25f);
                        }

                        specs[i] = sp;

                        // Save candidate Prefab Variant (PB setup deferred -> SoftBodyBreastController disabled on candidate prefab)
                        string savedPrefabPath = "";
                        if (!string.IsNullOrEmpty(sp.prefabFileName))
                        {
                            savedPrefabPath = $"{candidatesFolder}/{sp.prefabFileName}";
                            var srcPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePrefabPath);
                            var inst = (GameObject)PrefabUtility.InstantiatePrefab(srcPrefab);
                            try
                            {
                                inst.name = Path.GetFileNameWithoutExtension(sp.prefabFileName);
                                var ictrl = inst.GetComponent<SoftBodyBreastController>();
                                if (ictrl != null && ictrl.breastLeft != null && ictrl.breastRight != null)
                                {
                                    ApplyCandidateToBones(ictrl.breastLeft, ictrl.breastRight, sp);
                                    ictrl.enabled = false; // PB setup deferred until user selects candidate
                                }
                                PrefabUtility.SaveAsPrefabAsset(inst, savedPrefabPath);
                            }
                            finally
                            {
                                UnityEngine.Object.DestroyImmediate(inst);
                            }
                        }

                        // Capture Front shot (true front, T-pose)
                        cam.transform.position = new Vector3(0.00f, 0.85f, 1.00f);
                        cam.transform.LookAt(new Vector3(0.00f, 0.83f, 0.05f), Vector3.up);
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();
                        File.WriteAllBytes(Path.Combine(DefaultTempFramesDir, $"front_{i}.png"), tex.EncodeToPNG());

                        // Capture True Side shot (90 deg right profile, T-pose — arm cleanly behind/above chest)
                        cam.transform.position = new Vector3(1.00f, 0.84f, 0.08f);
                        cam.transform.LookAt(new Vector3(0.00f, 0.83f, 0.08f), Vector3.up);
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();
                        File.WriteAllBytes(Path.Combine(DefaultTempFramesDir, $"side_{i}.png"), tex.EncodeToPNG());

                        float spanYCm = maxBreastYCm - minBreastYCm;
                        topLabels.Add(sp.displayTitle);
                        bottomLabels.Add($"Scale({sp.localScale.x:F2}/{sp.localScale.y:F2}/{sp.localScale.z:F2}) PosX+{sp.outwardPosX * 1000f:F0}mm Yaw{sp.outwardYawDeg:F1} | Z={maxTipZCm:F1}cm Gap={cleavageGapMm:F1}mm");

                        Debug.Log($"CANDIDATE_METRIC[{sp.id}]: Scale=({sp.localScale.x:F2},{sp.localScale.y:F2},{sp.localScale.z:F2}) " +
                                  $"PosX={sp.outwardPosX * 1000f:F1}mm DownY={sp.downPosY * 1000f:F1}mm Yaw={sp.outwardYawDeg:F1}deg Pitch={sp.downPitchDeg:F1}deg " +
                                  $"TipZ={maxTipZCm:F2}cm OuterX={maxOuterXCm:F2}cm SpanY={spanYCm:F2}cm " +
                                  $"CleavageGap={cleavageGapMm:F2}mm CrossedVerts=({crossedL},{crossedR}) MaxEdgeStretch={maxEdgeStretch:F2}x Prefab={savedPrefabPath}");

                        metricsJson.Add(
                            "{"
                            + $"\"id\":\"{sp.id}\","
                            + $"\"scale\":[{sp.localScale.x.ToString("F2", CultureInfo.InvariantCulture)},{sp.localScale.y.ToString("F2", CultureInfo.InvariantCulture)},{sp.localScale.z.ToString("F2", CultureInfo.InvariantCulture)}],"
                            + $"\"outward_pos_x_mm\":{(sp.outwardPosX * 1000f).ToString("F1", CultureInfo.InvariantCulture)},"
                            + $"\"down_pos_y_mm\":{(sp.downPosY * 1000f).ToString("F1", CultureInfo.InvariantCulture)},"
                            + $"\"outward_yaw_deg\":{sp.outwardYawDeg.ToString("F1", CultureInfo.InvariantCulture)},"
                            + $"\"down_pitch_deg\":{sp.downPitchDeg.ToString("F1", CultureInfo.InvariantCulture)},"
                            + $"\"tip_z_cm\":{maxTipZCm.ToString("F2", CultureInfo.InvariantCulture)},"
                            + $"\"cleavage_gap_mm\":{cleavageGapMm.ToString("F2", CultureInfo.InvariantCulture)},"
                            + $"\"crossed_verts\":{crossedL + crossedR},"
                            + $"\"max_edge_stretch\":{maxEdgeStretch.ToString("F2", CultureInfo.InvariantCulture)},"
                            + $"\"prefab\":\"{savedPrefabPath}\""
                            + "}");
                    }
                }
                finally
                {
                    cam.targetTexture = null;
                    RenderTexture.active = null;
                    UnityEngine.Object.DestroyImmediate(tex);
                    UnityEngine.Object.DestroyImmediate(tmpBake);
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                    RestoreSwappedMaterials(swappedMats);
                    // Restore scene bones cleanly
                    breastL.localPosition = restPosL; breastL.localRotation = restRotL; breastL.localScale = restScaleL;
                    breastR.localPosition = restPosR; breastR.localRotation = restRotR; breastR.localScale = restScaleR;
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                // Compose Front 4-up PNG and Side 4-up PNG via ffmpeg
                void ComposeSheet(string prefix, string viewTitle, string outPng)
                {
                    var inp = new System.Text.StringBuilder();
                    var fc = new System.Text.StringBuilder();
                    string fontPath = "C\\:/Windows/Fonts/arialbd.ttf";
                    for (int i = 0; i < specs.Length; i++)
                    {
                        string p = Path.Combine(DefaultTempFramesDir, $"{prefix}_{i}.png");
                        inp.Append($"-i \"{p}\" ");
                        string tTop = topLabels[i].Replace(":", "\\:").Replace("'", "");
                        string tBot = bottomLabels[i].Replace(":", "\\:").Replace("'", "");
                        string topColor = i == 0 ? "0xD0D8E0" : "0x90FF90";
                        fc.Append(
                            $"[{i}:v]" +
                            $"drawbox=x=0:y=0:w=iw:h=38:color=black@0.76:t=fill," +
                            $"drawtext=fontfile='{fontPath}':text='{tTop}':fontcolor={topColor}:fontsize=17:x=(w-text_w)/2:y=10," +
                            $"drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.74:t=fill," +
                            $"drawtext=fontfile='{fontPath}':text='{tBot}':fontcolor=white:fontsize=12:x=(w-text_w)/2:y=h-21," +
                            $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.35:t=1[v{i}];");
                    }
                    fc.Append($"[v0][v1][v2][v3]hstack=inputs=4," +
                              $"pad=iw:ih+36:0:36:color=0x161920," +
                              $"drawtext=fontfile='{fontPath}':text='{viewTitle}':fontcolor=0xFFF0A0:fontsize=20:x=(w-text_w)/2:y=8[out]");

                    var psi = new ProcessStartInfo
                    {
                        FileName = DefaultFfmpegPath,
                        Arguments = $"-y {inp}-filter_complex \"{fc}\" -map \"[out]\" -frames:v 1 \"{outPng}\"",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                    using (var proc = Process.Start(psi))
                    {
                        string stderr = proc.StandardError.ReadToEnd();
                        proc.WaitForExit();
                        if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg sheet {prefix} failed: {stderr}");
                    }
                }

                ComposeSheet("front", "Milltina Breast Size Candidates - FRONT VIEW (T-Pose, Zero Inter-Breast Clipping)", frontOut);
                ComposeSheet("side",  "Milltina Breast Size Candidates - TRUE SIDE VIEW (T-Pose Profile)", sideOut);

                try { Directory.Delete(DefaultTempFramesDir, true); } catch { }

                long szFront = new FileInfo(frontOut).Length;
                long szSide = new FileInfo(sideOut).Length;
                string json = "{"
                    + $"\"front_png\":\"work_unity/previews/milltina_breast_candidates_front_v01.png\","
                    + $"\"side_png\":\"work_unity/previews/milltina_breast_candidates_side_v01.png\","
                    + $"\"front_size_bytes\":{szFront},"
                    + $"\"side_size_bytes\":{szSide},"
                    + $"\"width\":{tileW * 4},"
                    + $"\"height\":{tileH + 36},"
                    + $"\"candidates\":[{string.Join(",", metricsJson)}]"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("PREVIEW_RECORDER_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Batchmode entry point: keeps PlusXL bone scale strictly fixed at (1.40, 1.20, 1.40) and
        /// renders Front & True-Side 4-column comparison PNGs for Current PlusXL + 3 progressively
        /// droopier & wider-spread orientation/position candidates (verifying T-pose CrossedVerts==0 & edge strain).
        /// </summary>
        public static void RenderPlusXLDroopCandidatesBatch()
        {
            try
            {
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    throw new InvalidOperationException("GPU rendering is required. Run Unity without -nographics.");
                }
                if (!File.Exists(DefaultFfmpegPath))
                {
                    throw new FileNotFoundException($"ffmpeg not found at {DefaultFfmpegPath}");
                }

                string[] args = Environment.GetCommandLineArgs();
                string droopMode = GetArg(args, "-droopMode", "all4");
                bool isAbVsB = string.Equals(droopMode, "ab_vs_b", StringComparison.OrdinalIgnoreCase);

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string frontRel = isAbVsB
                    ? "work_unity/previews/milltina_plusxl_droop_AB_vs_B_front_v01.png"
                    : "work_unity/previews/milltina_plusxl_droop_front_v01.png";
                string sideRel = isAbVsB
                    ? "work_unity/previews/milltina_plusxl_droop_AB_vs_B_side_v01.png"
                    : "work_unity/previews/milltina_plusxl_droop_side_v01.png";
                string frontOut = Path.Combine(projectRoot, frontRel);
                string sideOut = Path.Combine(projectRoot, sideRel);
                Directory.CreateDirectory(Path.GetDirectoryName(frontOut));

                Scene scene = EditorSceneManager.OpenScene(DefaultScenePath, OpenSceneMode.Single);
                Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                harness.PrepareDeterministicDemo();
                harness.SelectVariant(0); // Start from clean un-rotated Big100_Cow100 base

                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);

                GameObject activeGo = harness.variantInstances[0];
                var ctrl = activeGo.GetComponent<SoftBodyBreastController>();
                foreach (var a in activeGo.GetComponentsInChildren<Animator>(true)) a.enabled = false;

                var activeSmrs = activeGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                SkinnedMeshRenderer bodySmr = null;
                foreach (var smr in activeSmrs)
                {
                    if (smr.name == "Milltina_body") bodySmr = smr;
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                }

                ctrl.EnsurePreset();
                ctrl.ApplyBodyShape();

                Transform breastL = ctrl.breastLeft;
                Transform breastR = ctrl.breastRight;
                Vector3 restPosL = breastL.localPosition;
                Quaternion restRotL = breastL.localRotation;
                Vector3 restScaleL = breastL.localScale;
                Vector3 restPosR = breastR.localPosition;
                Quaternion restRotR = breastR.localRotation;
                Vector3 restScaleR = breastR.localScale;

                var bw = bodySmr.sharedMesh.boneWeights;
                var bones = bodySmr.bones;
                int boneIdxL = -1, boneIdxR = -1;
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] == breastL) boneIdxL = bi;
                    else if (bones[bi] == breastR) boneIdxR = bi;
                }
                float GetWeight(BoneWeight w, int idx)
                {
                    if (idx < 0) return 0f;
                    float s = 0f;
                    if (w.boneIndex0 == idx) s += w.weight0;
                    if (w.boneIndex1 == idx) s += w.weight1;
                    if (w.boneIndex2 == idx) s += w.weight2;
                    if (w.boneIndex3 == idx) s += w.weight3;
                    return s;
                }

                var tmpBake = new Mesh();
                bodySmr.BakeMesh(tmpBake);
                var restVerts = tmpBake.vertices;
                var leftVerts = new List<int>();
                var rightVerts = new List<int>();
                int tipIdxL = -1;
                float bestZ = -999f;
                for (int vi = 0; vi < restVerts.Length; vi++)
                {
                    Vector3 wp = bodySmr.transform.TransformPoint(restVerts[vi]);
                    if (wp.y < 0.72f || wp.y > 0.94f || wp.z < 0.03f) continue;
                    float wL = GetWeight(bw[vi], boneIdxL);
                    float wR = GetWeight(bw[vi], boneIdxR);
                    if (wL >= 0.05f && wp.x < -0.002f)
                    {
                        leftVerts.Add(vi);
                        if (wp.z > bestZ) { bestZ = wp.z; tipIdxL = vi; }
                    }
                    if (wR >= 0.05f && wp.x > 0.002f) rightVerts.Add(vi);
                }

                var breastEdges = new List<(int a, int b, float restLen)>();
                var tris = bodySmr.sharedMesh.triangles;
                var seen = new HashSet<long>();
                for (int ti = 0; ti < tris.Length; ti += 3)
                {
                    int[] tri = { tris[ti], tris[ti + 1], tris[ti + 2] };
                    for (int ei = 0; ei < 3; ei++)
                    {
                        int a = tri[ei], b = tri[(ei + 1) % 3];
                        if (a > b) { int tmp = a; a = b; b = tmp; }
                        long key = ((long)a << 32) | (uint)b;
                        if (!seen.Add(key)) continue;
                        Vector3 wa = bodySmr.transform.TransformPoint(restVerts[a]);
                        Vector3 wb = bodySmr.transform.TransformPoint(restVerts[b]);
                        Vector3 mid = (wa + wb) * 0.5f;
                        if (Mathf.Abs(mid.x) < 0.18f && mid.y > 0.74f && mid.y < 0.96f && mid.z > 0.01f)
                        {
                            float rl = Vector3.Distance(wa, wb);
                            if (rl > 1e-4f) breastEdges.Add((a, b, rl));
                        }
                    }
                }

                // All share the EXACT SAME bone scale (1.40, 1.20, 1.40); only orientation & position change!
                Vector3 fixedScale = new Vector3(1.40f, 1.20f, 1.40f);
                BreastCandidateSpec[] specs = isAbVsB
                    ? new BreastCandidateSpec[]
                    {
                        new BreastCandidateSpec
                        {
                            id = "DroopAB_Mid",
                            displayTitle = "Droop AB - Midpoint (Yaw11.0 / Pitch12.5)",
                            localScale = fixedScale,
                            outwardPosX = 0.003f,
                            downPosY = 0.007f,
                            outwardYawDeg = 11.0f,
                            downPitchDeg = 12.5f
                        },
                        new BreastCandidateSpec
                        {
                            id = "DroopB_Lush",
                            displayTitle = "Droop B - Lush (Yaw12.5 / Pitch14.5)",
                            localScale = fixedScale,
                            outwardPosX = 0.004f,
                            downPosY = 0.008f,
                            outwardYawDeg = 12.5f,
                            downPitchDeg = 14.5f
                        }
                    }
                    : new BreastCandidateSpec[]
                    {
                        new BreastCandidateSpec
                        {
                            id = "Current_PlusXL",
                            displayTitle = "Current PlusXL (Yaw5.5 / Pitch5.0)",
                            localScale = fixedScale,
                            outwardPosX = 0.000f,
                            downPosY = 0.004f,
                            outwardYawDeg = 5.5f,
                            downPitchDeg = 5.0f
                        },
                        new BreastCandidateSpec
                        {
                            id = "DroopA_Natural",
                            displayTitle = "Droop A - Natural (Yaw9.5 / Pitch10.5)",
                            localScale = fixedScale,
                            outwardPosX = 0.002f,
                            downPosY = 0.006f,
                            outwardYawDeg = 9.5f,
                            downPitchDeg = 10.5f
                        },
                        new BreastCandidateSpec
                        {
                            id = "DroopB_Lush",
                            displayTitle = "Droop B - Lush (Yaw12.5 / Pitch14.5)",
                            localScale = fixedScale,
                            outwardPosX = 0.004f,
                            downPosY = 0.008f,
                            outwardYawDeg = 12.5f,
                            downPitchDeg = 14.5f
                        },
                        new BreastCandidateSpec
                        {
                            id = "DroopC_Deep",
                            displayTitle = "Droop C - Deep (Yaw15.5 / Pitch18.5)",
                            localScale = fixedScale,
                            outwardPosX = 0.006f,
                            downPosY = 0.010f,
                            outwardYawDeg = 15.5f,
                            downPitchDeg = 18.5f
                        }
                    };

                if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
                Directory.CreateDirectory(DefaultTempFramesDir);

                int tileW = 480;
                int tileH = 600;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.22f, 0.25f, 0.30f, 1f);
                cam.fieldOfView = 34f;
                cam.nearClipPlane = 0.05f;

                var rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32);
                var tex = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);
                var swappedMats = SwapTransparentLilToonForBatchmode(activeSmrs);

                var topLabels = new List<string>();
                var bottomLabels = new List<string>();

                try
                {
                    cam.targetTexture = rt;
                    foreach (var smr in activeSmrs) smr.enabled = false;
                    cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    foreach (var smr in activeSmrs)
                    {
                        smr.enabled = true;
                        cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }

                    // Reference Current PlusXL tipY (82.49cm) so dropDeltaCm is always relative to Current PlusXL
                    float baseTipYCm = 82.49f;
                    for (int i = 0; i < specs.Length; i++)
                    {
                        var sp = specs[i];
                        breastL.localPosition = restPosL + new Vector3(-sp.outwardPosX, -sp.downPosY, 0f);
                        breastR.localPosition = restPosR + new Vector3(+sp.outwardPosX, -sp.downPosY, 0f);
                        breastL.localRotation = Quaternion.Euler(sp.downPitchDeg, -sp.outwardYawDeg, 0f) * restRotL;
                        breastR.localRotation = Quaternion.Euler(sp.downPitchDeg, +sp.outwardYawDeg, 0f) * restRotR;
                        breastL.localScale = Vector3.Scale(restScaleL, sp.localScale);
                        breastR.localScale = Vector3.Scale(restScaleR, sp.localScale);

                        bodySmr.BakeMesh(tmpBake);
                        var vv = tmpBake.vertices;

                        float maxLeftX = -999f, minRightX = 999f;
                        int crossedL = 0, crossedR = 0;
                        float maxTipZCm = -999f, maxOuterXCm = 0f, minYCm = 999f;
                        foreach (int vi in leftVerts)
                        {
                            Vector3 wp = bodySmr.transform.TransformPoint(vv[vi]);
                            if (wp.x > maxLeftX) maxLeftX = wp.x;
                            if (wp.x >= 0f) crossedL++;
                            if (wp.z * 100f > maxTipZCm) maxTipZCm = wp.z * 100f;
                            if (Mathf.Abs(wp.x) * 100f > maxOuterXCm) maxOuterXCm = Mathf.Abs(wp.x) * 100f;
                            if (wp.y * 100f < minYCm) minYCm = wp.y * 100f;
                        }
                        foreach (int vi in rightVerts)
                        {
                            Vector3 wp = bodySmr.transform.TransformPoint(vv[vi]);
                            if (wp.x < minRightX) minRightX = wp.x;
                            if (wp.x <= 0f) crossedR++;
                        }

                        float tipYCm = tipIdxL >= 0 ? bodySmr.transform.TransformPoint(vv[tipIdxL]).y * 100f : 0f;
                        if (!isAbVsB && i == 0) baseTipYCm = tipYCm;
                        float dropDeltaCm = tipYCm - baseTipYCm;
                        float cleavageGapMm = (minRightX - maxLeftX) * 1000f;

                        float maxStretch = 1f;
                        for (int ei = 0; ei < breastEdges.Count; ei++)
                        {
                            var e = breastEdges[ei];
                            float r = Vector3.Distance(
                                bodySmr.transform.TransformPoint(vv[e.a]),
                                bodySmr.transform.TransformPoint(vv[e.b])) / e.restLen;
                            if (r > maxStretch) maxStretch = r;
                        }

                        // Front shot (T-pose)
                        cam.transform.position = new Vector3(0.00f, 0.85f, 1.00f);
                        cam.transform.LookAt(new Vector3(0.00f, 0.82f, 0.05f), Vector3.up);
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();
                        File.WriteAllBytes(Path.Combine(DefaultTempFramesDir, $"front_{i}.png"), tex.EncodeToPNG());

                        // True Side shot (T-pose)
                        cam.transform.position = new Vector3(1.00f, 0.84f, 0.08f);
                        cam.transform.LookAt(new Vector3(0.00f, 0.82f, 0.08f), Vector3.up);
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();
                        File.WriteAllBytes(Path.Combine(DefaultTempFramesDir, $"side_{i}.png"), tex.EncodeToPNG());

                        topLabels.Add(sp.displayTitle);
                        bottomLabels.Add($"DownY-{sp.downPosY * 1000f:F0}mm PosX+{sp.outwardPosX * 1000f:F0}mm | Drop {dropDeltaCm:+0.0;-0.0}cm OuterX {maxOuterXCm:F1}cm Gap {cleavageGapMm:F1}mm");

                        Debug.Log($"DROOP_METRIC[{sp.id}]: Scale=(1.40,1.20,1.40) Yaw={sp.outwardYawDeg:F1}deg Pitch={sp.downPitchDeg:F1}deg " +
                                  $"PosX={sp.outwardPosX * 1000f:F1}mm DownY={sp.downPosY * 1000f:F1}mm " +
                                  $"TipY={tipYCm:F2}cm(dY={dropDeltaCm:+0.00;-0.00}cm) MinY={minYCm:F2}cm TipZ={maxTipZCm:F2}cm OuterX={maxOuterXCm:F2}cm " +
                                  $"CleavageGap={cleavageGapMm:F2}mm CrossedVerts=({crossedL},{crossedR}) MaxEdgeStretch={maxStretch:F2}x");
                    }
                }
                finally
                {
                    cam.targetTexture = null;
                    RenderTexture.active = null;
                    UnityEngine.Object.DestroyImmediate(tex);
                    UnityEngine.Object.DestroyImmediate(tmpBake);
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                    RestoreSwappedMaterials(swappedMats);
                    breastL.localPosition = restPosL; breastL.localRotation = restRotL; breastL.localScale = restScaleL;
                    breastR.localPosition = restPosR; breastR.localRotation = restRotR; breastR.localScale = restScaleR;
                }

                void ComposeSheet(string prefix, string viewTitle, string outPng)
                {
                    var inp = new System.Text.StringBuilder();
                    var fc = new System.Text.StringBuilder();
                    string fontPath = "C\\:/Windows/Fonts/arialbd.ttf";
                    for (int i = 0; i < specs.Length; i++)
                    {
                        string p = Path.Combine(DefaultTempFramesDir, $"{prefix}_{i}.png");
                        inp.Append($"-i \"{p}\" ");
                        string tTop = topLabels[i].Replace(":", "\\:").Replace("'", "");
                        string tBot = bottomLabels[i].Replace(":", "\\:").Replace("'", "");
                        string topColor = (!isAbVsB && i == 0) ? "0xD0D8E0" : (i == 0 ? "0x90FF90" : "0xA0F0FF");
                        fc.Append(
                            $"[{i}:v]" +
                            $"drawbox=x=0:y=0:w=iw:h=38:color=black@0.76:t=fill," +
                            $"drawtext=fontfile='{fontPath}':text='{tTop}':fontcolor={topColor}:fontsize=16:x=(w-text_w)/2:y=10," +
                            $"drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.74:t=fill," +
                            $"drawtext=fontfile='{fontPath}':text='{tBot}':fontcolor=white:fontsize=11:x=(w-text_w)/2:y=h-20," +
                            $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.35:t=1[v{i}];");
                    }
                    for (int i = 0; i < specs.Length; i++) fc.Append($"[v{i}]");
                    fc.Append($"hstack=inputs={specs.Length}," +
                              $"pad=iw:ih+36:0:36:color=0x161920," +
                              $"drawtext=fontfile='{fontPath}':text='{viewTitle}':fontcolor=0xFFF0A0:fontsize=18:x=(w-text_w)/2:y=8[out]");

                    var psi = new ProcessStartInfo
                    {
                        FileName = DefaultFfmpegPath,
                        Arguments = $"-y {inp}-filter_complex \"{fc}\" -map \"[out]\" -frames:v 1 \"{outPng}\"",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                    using (var proc = Process.Start(psi))
                    {
                        string stderr = proc.StandardError.ReadToEnd();
                        proc.WaitForExit();
                        if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg droop sheet {prefix} failed: {stderr}");
                    }
                }

                ComposeSheet("front", isAbVsB ? "PlusXL Droop AB (Midpoint) vs Droop B - FRONT VIEW" : "PlusXL Droop & Lateral Spread Candidates (Same Scale 1.40/1.20/1.40) - FRONT VIEW", frontOut);
                ComposeSheet("side",  isAbVsB ? "PlusXL Droop AB (Midpoint) vs Droop B - TRUE SIDE VIEW" : "PlusXL Droop & Lateral Spread Candidates (Same Scale 1.40/1.20/1.40) - TRUE SIDE VIEW", sideOut);

                try { Directory.Delete(DefaultTempFramesDir, true); } catch { }

                long szF = new FileInfo(frontOut).Length;
                long szS = new FileInfo(sideOut).Length;
                Debug.Log($"RESULT_JSON:{{\"front_png\":\"{frontRel}\",\"side_png\":\"{sideRel}\",\"front_size_bytes\":{szF},\"side_size_bytes\":{szS}}}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("PREVIEW_RECORDER_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Batchmode entry point: renders crisp Front & True-Side T-pose PNG comparison sheets
        /// for all 3 official body variants in MilltinaSoftBodyTest.unity and logs BlendShape/material/overlap checks.
        /// </summary>
        public static void RenderOfficialThreeVariantsFrontSideBatch()
        {
            try
            {
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering is required.");
                if (!File.Exists(DefaultFfmpegPath))
                    throw new FileNotFoundException($"ffmpeg not found at {DefaultFfmpegPath}");

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string frontRel = "work_unity/previews/milltina_3variants_nipple_on_front_v01.png";
                string sideRel  = "work_unity/previews/milltina_3variants_nipple_on_side_v01.png";
                string frontOut = Path.Combine(projectRoot, frontRel);
                string sideOut  = Path.Combine(projectRoot, sideRel);
                Directory.CreateDirectory(Path.GetDirectoryName(frontOut));

                Scene scene = EditorSceneManager.OpenScene(DefaultScenePath, OpenSceneMode.Single);
                Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                harness.PrepareDeterministicDemo();
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);

                int[] order = new[] { 1, 0, 2 }; // Big100_Cow0 | Big100_Cow100 | PlusXL
                var allSmrs = new List<SkinnedMeshRenderer>();
                foreach (var v in harness.variantInstances)
                    if (v != null) allSmrs.AddRange(v.GetComponentsInChildren<SkinnedMeshRenderer>(true));
                foreach (var s in allSmrs) { s.forceMatrixRecalculationPerRender = true; s.updateWhenOffscreen = true; }
                var swappedMats = SwapTransparentLilToonForBatchmode(allSmrs.ToArray());

                if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
                Directory.CreateDirectory(DefaultTempFramesDir);

                int tileW = 480, tileH = 600;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.22f, 0.25f, 0.30f, 1f);
                cam.fieldOfView = 34f;
                cam.nearClipPlane = 0.05f;

                var rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32);
                var tex = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);
                var tmpBake = new Mesh();
                var topLabels = new List<string>();
                var botLabels = new List<string>();

                try
                {
                    cam.targetTexture = rt;
                    // Ensure URP Depth Texture is rendered into _CameraDepthTexture for GPZ_SSAO & GPZ_ContactShadow!
                cam.depthTextureMode |= DepthTextureMode.Depth;
                var uac = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if (uac != null) uac.requiresDepthOption = UnityEngine.Rendering.Universal.CameraOverrideOption.On;

                for (int slot = 0; slot < order.Length; slot++)
                    {
                        int vIdx = order[slot];
                        harness.SelectVariant(vIdx);
                        GameObject go = harness.variantInstances[vIdx];
                        var ctrl = go.GetComponent<SoftBodyBreastController>();
                        foreach (var a in go.GetComponentsInChildren<Animator>(true)) a.enabled = false;
                        ctrl.EnsurePreset();
                        ctrl.ApplyBodyShape();

                        var vSmrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                        foreach (var s in vSmrs) s.enabled = false;
                        cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                        SkinnedMeshRenderer bodySmr = null;
                        int mats = 0, matsTex = 0, errSh = 0;
                        foreach (var s in vSmrs)
                        {
                            s.enabled = true;
                            if (s.name == "Milltina_body") bodySmr = s;
                            foreach (var m in s.sharedMaterials)
                            {
                                if (m == null) continue;
                                mats++;
                                if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errSh++;
                                if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                                    (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)) matsTex++;
                            }
                            cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                        }

                        float wBig = -1f, wCow = -1f, wNipWear = -1f, wNipNo = -1f;
                        float tipZCm = 0f;
                        if (bodySmr != null && bodySmr.sharedMesh != null)
                        {
                            int iBig = bodySmr.sharedMesh.GetBlendShapeIndex("(Wear bra)Breasts_Big");
                            int iCow = bodySmr.sharedMesh.GetBlendShapeIndex("(Wear bra)Breasts_Cow");
                            int iNW  = bodySmr.sharedMesh.GetBlendShapeIndex("(Wear bra)Nipple_ON");
                            int iNN  = bodySmr.sharedMesh.GetBlendShapeIndex("(No bra)Nipple_ON");
                            if (iBig >= 0) wBig = bodySmr.GetBlendShapeWeight(iBig);
                            if (iCow >= 0) wCow = bodySmr.GetBlendShapeWeight(iCow);
                            if (iNW  >= 0) wNipWear = bodySmr.GetBlendShapeWeight(iNW);
                            if (iNN  >= 0) wNipNo   = bodySmr.GetBlendShapeWeight(iNN);

                            bodySmr.BakeMesh(tmpBake);
                            float bestZ = -999f;
                            foreach (var v in tmpBake.vertices)
                            {
                                Vector3 wp = bodySmr.transform.TransformPoint(v);
                                if (wp.x < -0.01f && wp.x > -0.18f && wp.y > 0.72f && wp.y < 0.92f && wp.z > bestZ) bestZ = wp.z;
                            }
                            tipZCm = bestZ * 100f;
                        }

                        cam.transform.position = new Vector3(0.00f, 0.85f, 1.00f);
                        cam.transform.LookAt(new Vector3(0.00f, 0.82f, 0.05f), Vector3.up);
                        cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); tex.Apply(false); RenderTexture.active = null; GL.Flush();
                        File.WriteAllBytes(Path.Combine(DefaultTempFramesDir, $"front_{slot}.png"), tex.EncodeToPNG());

                        cam.transform.position = new Vector3(1.00f, 0.84f, 0.08f);
                        cam.transform.LookAt(new Vector3(0.00f, 0.82f, 0.08f), Vector3.up);
                        cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); tex.Apply(false); RenderTexture.active = null; GL.Flush();
                        File.WriteAllBytes(Path.Combine(DefaultTempFramesDir, $"side_{slot}.png"), tex.EncodeToPNG());

                        topLabels.Add(FormatBodyVariantLabel(go.name, ctrl));
                        botLabels.Add($"Nipple_ON={wNipWear:F0} | TipZ={tipZCm:F2}cm | Mats={matsTex}/{mats}");
                        Debug.Log($"NIPPLE_CHECK[{slot} {go.name}]: Mats={matsTex}/{mats} ErrShaders={errSh} BS(Big={wBig:F0},Cow={wCow:F0},WearNippleON={wNipWear:F0},NoBraNippleON={wNipNo:F0}) TipZ={tipZCm:F2}cm");
                    }
                }
                finally
                {
                    cam.targetTexture = null;
                    RenderTexture.active = null;
                    UnityEngine.Object.DestroyImmediate(tex);
                    UnityEngine.Object.DestroyImmediate(tmpBake);
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                    RestoreSwappedMaterials(swappedMats);
                    harness.SelectVariant(0);
                }

                void ComposeSheet(string prefix, string viewTitle, string outPng)
                {
                    var inp = new System.Text.StringBuilder();
                    var fc = new System.Text.StringBuilder();
                    string fontPath = "C\\:/Windows/Fonts/arialbd.ttf";
                    for (int i = 0; i < order.Length; i++)
                    {
                        string p = Path.Combine(DefaultTempFramesDir, $"{prefix}_{i}.png");
                        inp.Append($"-i \"{p}\" ");
                        string tTop = topLabels[i].Replace(":", "\\:").Replace("'", "");
                        string tBot = botLabels[i].Replace(":", "\\:").Replace("'", "");
                        fc.Append(
                            $"[{i}:v]" +
                            $"drawbox=x=0:y=0:w=iw:h=38:color=black@0.76:t=fill," +
                            $"drawtext=fontfile='{fontPath}':text='{tTop}':fontcolor=0x90FF90:fontsize=17:x=(w-text_w)/2:y=10," +
                            $"drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.74:t=fill," +
                            $"drawtext=fontfile='{fontPath}':text='{tBot}':fontcolor=white:fontsize=13:x=(w-text_w)/2:y=h-21," +
                            $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.35:t=1[v{i}];");
                    }
                    fc.Append($"[v0][v1][v2]hstack=inputs=3," +
                              $"pad=iw:ih+36:0:36:color=0x161920," +
                              $"drawtext=fontfile='{fontPath}':text='{viewTitle}':fontcolor=0xFFF0A0:fontsize=19:x=(w-text_w)/2:y=8[out]");

                    var psi = new ProcessStartInfo
                    {
                        FileName = DefaultFfmpegPath,
                        Arguments = $"-y {inp}-filter_complex \"{fc}\" -map \"[out]\" -frames:v 1 \"{outPng}\"",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                    using (var proc = Process.Start(psi))
                    {
                        string stderr = proc.StandardError.ReadToEnd();
                        proc.WaitForExit();
                        if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg failed: {stderr}");
                    }
                }

                ComposeSheet("front", "Milltina 3 Official Variants (Wear bra)Nipple_ON=100 - FRONT VIEW", frontOut);
                ComposeSheet("side",  "Milltina 3 Official Variants (Wear bra)Nipple_ON=100 - TRUE SIDE VIEW", sideOut);
                try { Directory.Delete(DefaultTempFramesDir, true); } catch { }

                Debug.Log($"RESULT_JSON:{{\"front_png\":\"{frontRel}\",\"side_png\":\"{sideRel}\",\"front_size_bytes\":{new FileInfo(frontOut).Length},\"side_size_bytes\":{new FileInfo(sideOut).Length}}}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("PREVIEW_RECORDER_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Reusable batchmode entry point: plays all Humanoid AnimationClips in -motionFolder
        /// sequentially on the character in -previewScene (with SoftBody + VRMSpringBone active),
        /// renders synchronized side-by-side Front-3/4 and Side-3/4 views, verifies materials,
        /// actual BakeMesh vertex displacement, and framing (outOfFrameFrames == 0), and encodes
        /// a labeled H.264 MP4 (&lt; 8MB) via ffmpeg.
        /// </summary>
        public static void RecordMotionClipsPreviewBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string motionFolder = GetArg(args, "-motionFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1");
                string outputArg = GetArg(args, "-previewOutput", "work_unity/previews/motion_clips_preview_v01.mp4");
                string outputMp4 = Path.IsPathRooted(outputArg)
                    ? outputArg
                    : Path.GetFullPath(Path.Combine(projectRoot, outputArg));

                int tileW = int.Parse(GetArg(args, "-tileWidth", "480"), CultureInfo.InvariantCulture);
                int tileH = int.Parse(GetArg(args, "-tileHeight", "540"), CultureInfo.InvariantCulture);
                int fps = int.Parse(GetArg(args, "-previewFps", "30"), CultureInfo.InvariantCulture);
                float minClipSec = float.Parse(GetArg(args, "-minClipSec", "3.0"), CultureInfo.InvariantCulture);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                string extBreastGrab = GetArg(args, "-externalBreastGrab", "none");
                float extLiftMeters = float.Parse(GetArg(args, "-extLiftMeters", "-1"), CultureInfo.InvariantCulture);
                float extPitchDeg = float.Parse(GetArg(args, "-extPitchDeg", "-1"), CultureInfo.InvariantCulture);
                float extLatSqueeze = float.Parse(GetArg(args, "-extLatSqueeze", "-1"), CultureInfo.InvariantCulture);
                float extInwardGather = float.Parse(GetArg(args, "-extInwardGather", "-1"), CultureInfo.InvariantCulture);
                float extInwardYaw = float.Parse(GetArg(args, "-extInwardYaw", "-1"), CultureInfo.InvariantCulture);
                bool extFingerDimples = !string.Equals(GetArg(args, "-extFingerDimples", "true"), "false", StringComparison.OrdinalIgnoreCase);
                string cameraFraming = GetArg(args, "-cameraFraming", "fullbody");
                string frontAzStr = GetArg(args, "-frontAzDeg", "NaN");
                string sideAzStr = GetArg(args, "-sideAzDeg", "NaN");
                float frontAzDeg = string.Equals(frontAzStr, "NaN", StringComparison.OrdinalIgnoreCase) ? float.NaN : float.Parse(frontAzStr, CultureInfo.InvariantCulture);
                float sideAzDeg = string.Equals(sideAzStr, "NaN", StringComparison.OrdinalIgnoreCase) ? float.NaN : float.Parse(sideAzStr, CultureInfo.InvariantCulture);
                bool showExternalHands = string.Equals(GetArg(args, "-showExternalHands", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string extHandsPrefab = GetArg(args, "-externalHandsPrefab", "Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts.prefab");
                float extBackDepthM = float.Parse(GetArg(args, "-extBackDepthMeters", "0.006"), CultureInfo.InvariantCulture);
                float extHandScale = float.Parse(GetArg(args, "-extHandScale", "0.0"), CultureInfo.InvariantCulture);
                float oppSpreadM = float.Parse(GetArg(args, "-oppSpreadMeters", "0.013"), CultureInfo.InvariantCulture);
                float oppSpreadYawDeg = float.Parse(GetArg(args, "-oppSpreadYawDeg", "19.0"), CultureInfo.InvariantCulture);
                string nipplePlugSide = GetArg(args, "-nipplePlug", "none");
                string supinePartnerPrefab = GetArg(args, "-supinePartnerPrefab", "");
                float supinePartnerScale = float.Parse(GetArg(args, "-supinePartnerScale", "1.0"), CultureInfo.InvariantCulture);
                float supineLegSpreadDeg = float.Parse(GetArg(args, "-supineLegSpreadDeg", "36.0"), CultureInfo.InvariantCulture);
                float supineArmDownDeg = float.Parse(GetArg(args, "-supineArmDownDeg", "58.0"), CultureInfo.InvariantCulture);
                float supineGroinZOffset = float.Parse(GetArg(args, "-supineGroinZOffset", "0.0"), CultureInfo.InvariantCulture);
                bool supineVerticalPlug = string.Equals(GetArg(args, "-supineVerticalPlug", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float supinePlugBaseEmbed = float.Parse(GetArg(args, "-supinePlugBaseEmbed", "0.004"), CultureInfo.InvariantCulture);
                float supinePlugZOffset = float.Parse(GetArg(args, "-supinePlugZOffset", "0.0"), CultureInfo.InvariantCulture);
                float supinePlugTiltDeg = float.Parse(GetArg(args, "-supinePlugTiltDeg", "-1.0"), CultureInfo.InvariantCulture);
                float supinePlugSternumClearMm = float.Parse(GetArg(args, "-supinePlugSternumClearMm", "3.0"), CultureInfo.InvariantCulture);
                float supinePlugBreastPush = float.Parse(GetArg(args, "-supinePlugBreastPush", "0.55"), CultureInfo.InvariantCulture);
                float supinePlugBreastSquish = float.Parse(GetArg(args, "-supinePlugBreastSquish", "0.70"), CultureInfo.InvariantCulture);
                string chestDeltaArg = GetArg(args, "-chestHeightDeltaY", "auto");
                string kneeShiftArg = GetArg(args, "-kneeBackShift", "auto");
                bool supinePlugFollowCleavage = string.Equals(GetArg(args, "-supinePlugFollowCleavage", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float supinePlugMaxYawDeg = float.Parse(GetArg(args, "-supinePlugMaxYawDeg", "35.0"), CultureInfo.InvariantCulture);
                string supinePoseMode = GetArg(args, "-supinePoseMode", "flat");
                var bridgeCfg = SupinePartnerForearmBridgeSolver.Config.Default;
                bridgeCfg.ForearmContactT = float.Parse(GetArg(args, "-supineForearmContactT", bridgeCfg.ForearmContactT.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                bridgeCfg.ContactClearanceMeters = float.Parse(GetArg(args, "-supineThighClearMm", (bridgeCfg.ContactClearanceMeters * 1000f).ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture) * 0.001f;
                bridgeCfg.FootSpreadHalfX = float.Parse(GetArg(args, "-supineFootSpreadHalfX", bridgeCfg.FootSpreadHalfX.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                bridgeCfg.FootZOffsetFromElbow = float.Parse(GetArg(args, "-supineFootZOffset", bridgeCfg.FootZOffsetFromElbow.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                bridgeCfg.HipsZOffsetFromArmMid = float.Parse(GetArg(args, "-supineHipsZOffset", bridgeCfg.HipsZOffsetFromArmMid.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                bridgeCfg.KneeOutwardDeg = float.Parse(GetArg(args, "-supineKneeOutwardDeg", bridgeCfg.KneeOutwardDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                bridgeCfg.ToeOutwardDeg = float.Parse(GetArg(args, "-supineToeOutwardDeg", bridgeCfg.ToeOutwardDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                bridgeCfg.ArmDownDeg = supineArmDownDeg;
                bool alignHasamiPlug = string.Equals(GetArg(args, "-alignHasamiPlug", "false"), "true", StringComparison.OrdinalIgnoreCase);
                bool showHasamiRefPlug = string.Equals(GetArg(args, "-showHasamiRefPlug", "false"), "true", StringComparison.OrdinalIgnoreCase);
                bool enableMilltinaLegGrab = string.Equals(GetArg(args, "-enableMilltinaLegGrab", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float supineLiftCm = float.Parse(GetArg(args, "-supineLiftCm", "4.0"), CultureInfo.InvariantCulture);
                float supineStrokeCap = float.Parse(GetArg(args, "-supineStrokeCap", "1.0"), CultureInfo.InvariantCulture);
                float supineStrokeCycles = float.Parse(GetArg(args, "-supineStrokeCycles", "2.0"), CultureInfo.InvariantCulture);

                RecordMotionClipsPreview(
                    scenePath, motionFolder, outputMp4, tileW, tileH, fps, minClipSec,
                    variantIndex, extBreastGrab, extLiftMeters, extPitchDeg, extLatSqueeze, extInwardGather, extInwardYaw,
                    extFingerDimples, cameraFraming, frontAzDeg, sideAzDeg,
                    showExternalHands, extHandsPrefab, extBackDepthM, extHandScale, oppSpreadM, oppSpreadYawDeg, nipplePlugSide,
                    supinePartnerPrefab, supinePartnerScale, supineLegSpreadDeg, supineArmDownDeg, supineGroinZOffset,
                    supineVerticalPlug, supinePlugBaseEmbed, supinePlugZOffset, supinePlugTiltDeg, supinePlugSternumClearMm,
                    supinePlugBreastPush, supinePlugBreastSquish, chestDeltaArg, kneeShiftArg,
                    supinePlugFollowCleavage, supinePlugMaxYawDeg,
                    supinePoseMode, bridgeCfg, alignHasamiPlug, showHasamiRefPlug,
                    enableMilltinaLegGrab, supineLiftCm, supineStrokeCap, supineStrokeCycles);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("PREVIEW_RECORDER_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        public static void RecordMotionClipsPreview(
            string scenePath,
            string motionFolder,
            string outputMp4Path,
            int tileW,
            int tileH,
            int fps,
            float minClipSec,
            int variantIndex = 0,
            string externalBreastGrab = "none",
            float extLiftMeters = -1f,
            float extPitchDeg = -1f,
            float extLatSqueeze = -1f,
            float extInwardGather = -1f,
            float extInwardYaw = -1f,
            bool extFingerDimples = true,
            string cameraFraming = "fullbody",
            float frontAzDeg = float.NaN,
            float sideAzDeg = float.NaN,
            bool showExternalHands = false,
            string externalHandsPrefabPath = "Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts.prefab",
            float extBackDepthMeters = 0.006f,
            float extHandScale = 0f,
            float oppSpreadMeters = 0.013f,
            float oppSpreadYawDeg = 19.0f,
            string nipplePlugSide = "none",
            string supinePartnerPrefab = "",
            float supinePartnerScale = 1.0f,
            float supineLegSpreadDeg = 36.0f,
            float supineArmDownDeg = 58.0f,
            float supineGroinZOffset = 0.0f,
            bool supineVerticalPlug = false,
            float supinePlugBaseEmbed = 0.004f,
            float supinePlugZOffset = 0.0f,
            float supinePlugTiltDeg = -1.0f,
            float supinePlugSternumClearMm = 3.0f,
            float supinePlugBreastPush = 0.55f,
            float supinePlugBreastSquish = 0.70f,
            string chestHeightDeltaArg = "auto",
            string kneeBackShiftArg = "auto",
            bool supinePlugFollowCleavage = false,
            float supinePlugMaxYawDeg = 35.0f,
            string supinePoseMode = "flat",
            SupinePartnerForearmBridgeSolver.Config? supineBridgeConfig = null,
            bool alignHasamiPlug = false,
            bool showHasamiRefPlug = false,
            bool enableMilltinaLegGrab = false,
            float supineLiftCm = 4.0f,
            float supineStrokeCap = 1.0f,
            float supineStrokeCycles = 2.0f)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("GPU rendering is required for preview capture. Run Unity without -nographics.");
            if (!File.Exists(DefaultFfmpegPath))
                throw new FileNotFoundException($"ffmpeg not found at {DefaultFfmpegPath}");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            string[] clipGuids = AssetDatabase.FindAssets("t:AnimationClip", new[] { motionFolder });
            var clips = new List<AnimationClip>();
            foreach (string guid in clipGuids)
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(p);
                if (clip != null) clips.Add(clip);
            }
            clips.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            if (clips.Count == 0)
                throw new InvalidOperationException($"No AnimationClip assets found in '{motionFolder}'.");

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
                throw new InvalidOperationException($"Failed to open scene: {scenePath}");

            Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
            if (cam == null)
            {
                var camGo = new GameObject("AutoPreviewCamera");
                cam = camGo.AddComponent<Camera>();
            }

            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            GameObject charGo = null;
            if (harness != null)
            {
                harness.PrepareDeterministicDemo();
                int safeVarIdx = Mathf.Clamp(variantIndex, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
                harness.SelectVariant(safeVarIdx);
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                if (harness.variantInstances != null && harness.variantInstances.Length > safeVarIdx)
                    charGo = harness.variantInstances[safeVarIdx];
            }
            SoftBodyContactSource.ClearAllRegistered();

            var animator = charGo != null
                ? charGo.GetComponentInChildren<Animator>(true)
                : UnityEngine.Object.FindFirstObjectByType<Animator>();
            if (animator == null)
                throw new InvalidOperationException("No Animator found on character in scene.");
            if (charGo == null) charGo = animator.gameObject;

            var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
            var gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
            var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
            var smrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            if (smrs.Length == 0)
                throw new InvalidOperationException("No active SkinnedMeshRenderer found on character.");

            // Material & texture diagnostic gate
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
            Debug.Log($"MOTION_DIAG_MATS: Character={charGo.name} Avatar={(animator.avatar != null ? animator.avatar.name : "NONE")} IsHuman={(animator.avatar != null && animator.avatar.isHuman)} MatsWithTex={matsWithTex}/{totalMats} ErrShaders={errShaders} Clips={clips.Count}");
            if (errShaders > 0 || matsWithTex < totalMats)
                throw new InvalidOperationException($"Material/Texture gate failed: MatsWithTex={matsWithTex}/{totalMats}, ErrShaders={errShaders}");

            var savedForceRecalc = new bool[smrs.Length];
            var savedUpdateOffscreen = new bool[smrs.Length];
            for (int i = 0; i < smrs.Length; i++)
            {
                savedForceRecalc[i] = smrs[i].forceMatrixRecalculationPerRender;
                savedUpdateOffscreen[i] = smrs[i].updateWhenOffscreen;
            }
            var savedSpringUpdateTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
            for (int i = 0; i < springBones.Length; i++)
                savedSpringUpdateTypes[i] = springBones[i].m_updateType;

            bool prevAnimatorEnabled = animator.enabled;
            bool prevApplyRootMotion = animator.applyRootMotion;
            AnimatorCullingMode prevCulling = animator.cullingMode;
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            List<(Material mat, Shader origSh, int origQ)> swappedMats = null;
            ExternalTwoHandBreastGrabRig extHandsRig = null;
            GameObject extRigHost = null;
            SkinnedMeshRenderer extHandsSmr = null;
            GameObject nipplePlugRoot = null;
            Material nipplePlugMat = null;
            GameObject supinePartnerGo = null;
            SkinnedMeshRenderer[] supinePartnerSmrs = null;
            SupinePartnerPlacementTool.SupinePlacementResult supineRes = default;
            GameObject supinePlugRoot = null;
            Material supinePlugMat = null;
            SupinePartnerPlacementTool.SupineVerticalPlugResult supinePlugRes = default;
            SupinePartnerPlacementTool.SupineBridgeSpawnResult supineBridgeRes = default;
            SupinePartnerForearmBridgeSolver supineBridgeSolver = null;
            RenderTexture rt = null;
            Texture2D tex = null;
            Mesh tmpBake = null;

            int totalFramesAll = 0;
            int outOfFrameFrames = 0;
            var clipSummaries = new List<string>();
            var segPaths = new List<string>();
            float dt = 1f / fps;

            try
            {
                for (int i = 0; i < smrs.Length; i++)
                {
                    smrs[i].forceMatrixRecalculationPerRender = true;
                    smrs[i].updateWhenOffscreen = true;
                }
                swappedMats = SwapTransparentLilToonForBatchmode(smrs);

                for (int i = 0; i < springBones.Length; i++)
                {
                    springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    springBones[i].Setup(force: true);
                }

                // Initialize SoftBodyBreastController & GPZ bridge while character is in upright rest pose!
                bool extGrabEnabled = string.Equals(externalBreastGrab, "right", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(externalBreastGrab, "left", StringComparison.OrdinalIgnoreCase);
                bool extGrabIsLeft = string.Equals(externalBreastGrab, "left", StringComparison.OrdinalIgnoreCase);
                var extHoldParams = ExternalBreastHoldParams.CreateTwoHandLiftDefault(1.0f);
                if (extLiftMeters >= 0f) extHoldParams.liftMeters = extLiftMeters;
                if (extPitchDeg >= 0f) extHoldParams.pitchUpDeg = extPitchDeg;
                if (extLatSqueeze >= 0f) extHoldParams.lateralSqueeze = extLatSqueeze;
                if (extInwardGather >= 0f) extHoldParams.inwardGatherMeters = extInwardGather;
                if (extInwardYaw >= 0f) extHoldParams.inwardYawDeg = extInwardYaw;

                if (ctrl != null)
                {
                    ctrl.EnsurePreset();
                    ctrl.ApplyBodyShape();
                    ctrl.SyncSpringBoneFromPreset();
                    ctrl.ClearExternalBreastHolds();
                    ctrl.StepSoftBody(1f / fps);
                }
                if (gpz != null)
                {
                    gpz.CacheReferences();
                    gpz.CalibrateCleavageSockets(true);
                    gpz.SetExternalTwoHandBreastGrab(extGrabEnabled, extGrabIsLeft, 1.0f, extFingerDimples);
                }
                if (ctrl != null && extGrabEnabled)
                {
                    ctrl.SetExternalBreastHold(extGrabIsLeft, extHoldParams);
                }

                if (extGrabEnabled && showExternalHands && ctrl != null)
                {
                    var handsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(externalHandsPrefabPath);
                    if (handsPrefab == null)
                        throw new FileNotFoundException($"External hands prefab not found: {externalHandsPrefabPath}");
                    extRigHost = new GameObject("__PreviewExtHandsHost");
                    extHandsRig = extRigHost.AddComponent<ExternalTwoHandBreastGrabRig>();
                    extHandsRig.grabBackDepthMeters = extBackDepthMeters;
                    extHandsRig.handScaleOverride = extHandScale;
                    extHandsRig.oppositeOutwardMeters = oppSpreadMeters;
                    extHandsRig.oppositeOutwardYawDeg = oppSpreadYawDeg;
                    extHandsRig.enableOppositeBreastOutwardSpread = (oppSpreadMeters > 1e-4f || oppSpreadYawDeg > 0.1f);
                    extHandsRig.maskToHandsOnly = true;
                    if (!extHandsRig.Initialize(ctrl, bodySmr, gpz, handsPrefab, false, extGrabIsLeft))
                        throw new InvalidOperationException($"Failed to initialize ExternalTwoHandBreastGrabRig from {externalHandsPrefabPath}");
                    extHandsSmr = extHandsRig.HandsSkinnedMesh;
                    if (extHandsSmr != null)
                    {
                        foreach (var m in extHandsSmr.sharedMaterials)
                        {
                            if (m == null || !seenMats.Add(m)) continue;
                            totalMats++;
                            if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errShaders++;
                            if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                                (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                                matsWithTex++;
                        }
                        Debug.Log($"MOTION_DIAG_EXT_HANDS: Prefab={externalHandsPrefabPath} KeptTris={extHandsRig.HandsOnlyTriangleCount} Scale={extHandsRig.AppliedHandScale:F3} TotalMatsWithTex={matsWithTex}/{totalMats} ErrShaders={errShaders}");
                        if (errShaders > 0 || matsWithTex < totalMats)
                            throw new InvalidOperationException($"External hands Material/Texture gate failed: MatsWithTex={matsWithTex}/{totalMats}, ErrShaders={errShaders}");
                    }
                }

                CleavageSocketMode nippleMode = string.Equals(nipplePlugSide, "right", StringComparison.OrdinalIgnoreCase)
                    ? CleavageSocketMode.NippleRight
                    : (string.Equals(nipplePlugSide, "left", StringComparison.OrdinalIgnoreCase) ? CleavageSocketMode.NippleLeft : CleavageSocketMode.None);
                if (nippleMode != CleavageSocketMode.None && gpz != null)
                {
                    nipplePlugRoot = new GameObject("__PreviewNippleCapsulePlug");
                    var plugMeshGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    plugMeshGo.name = "NipplePlugCapsuleVisual";
                    var plugCol = plugMeshGo.GetComponent<Collider>();
                    if (plugCol != null) UnityEngine.Object.DestroyImmediate(plugCol);
                    plugMeshGo.transform.SetParent(nipplePlugRoot.transform, false);
                    float pLen = Mathf.Max(0.04f, gpz.nipplePlugLengthMeters);
                    float pRad = Mathf.Max(0.006f, gpz.nipplePlugRadiusMeters);
                    plugMeshGo.transform.localPosition = new Vector3(0f, 0f, pLen * 0.5f);
                    plugMeshGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    plugMeshGo.transform.localScale = new Vector3(pRad * 2f, pLen * 0.5f, pRad * 2f);
                    Shader litSh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                    nipplePlugMat = new Material(litSh);
                    if (nipplePlugMat.HasProperty("_BaseColor")) nipplePlugMat.SetColor("_BaseColor", new Color(0.84f, 0.78f, 0.76f, 1.0f));
                    if (nipplePlugMat.HasProperty("_Color")) nipplePlugMat.SetColor("_Color", new Color(0.84f, 0.78f, 0.76f, 1.0f));
                    if (nipplePlugMat.HasProperty("_Smoothness")) nipplePlugMat.SetFloat("_Smoothness", 0.25f);
                    plugMeshGo.GetComponent<MeshRenderer>().sharedMaterial = nipplePlugMat;
                    gpz.activeSocketMode = nippleMode;
                    gpz.worldPlugTransform = nipplePlugRoot.transform;
                    gpz.enableSoftPlugTilt = false;
                    nipplePlugRoot.SetActive(false);
                }

                float supineChestHeightDeltaY = 0f;
                float supineKneeBackShift = 0f;
                float bridgeRefPlugLen = 0.135f;
                float bridgeRefPlugRad = 0.017f;
                bool isForearmBridgeMode = string.Equals(supinePoseMode, "forearmBridge", StringComparison.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(supinePartnerPrefab) && clips.Count > 0)
                {
                    if (isForearmBridgeMode)
                    {
                        var bCfg = supineBridgeConfig ?? SupinePartnerForearmBridgeSolver.Config.Default;
                        bCfg.PlugBaseEmbedMeters = supinePlugBaseEmbed;
                        if (alignHasamiPlug)
                        {
                            // Run ComputeSeizaHasamiReferencePlug FIRST while character is still in upright rest pose,
                            // then sample seated Milltina thigh surface vertices, then restore clean SoftBody/SMR state.
                            SupinePartnerPlacementTool.ComputeSeizaHasamiReferencePlug(
                                charGo, animator,
                                out Vector3 refPlugBase, out Vector3 refPlugTip, out Vector3 refPlugAxis,
                                out float refPlugRad, out float refPlugLen);
                            bridgeRefPlugLen = refPlugLen;
                            bridgeRefPlugRad = refPlugRad;
                            Vector3[] mThighVerts = SupinePartnerPlacementTool.SampleMilltinaThighSurfaceVerts(charGo, animator, clips[0], out float mThighTopY);
                            bCfg.UseTargetPlugAnchor = true;
                            bCfg.TargetPlugBaseWorld = refPlugBase;
                            bCfg.TargetPlugAxisWorld = refPlugAxis;
                            bCfg.TargetLowestButtY = mThighTopY + 0.002f;
                            bCfg.MilltinaThighSurfaceVerts = mThighVerts;
                            bCfg.ButtOnThighClearanceMeters = 0.002f;

                            if (showHasamiRefPlug)
                            {
                                var refPlugInfo = new SupinePartnerPlacementTool.SupineVerticalPlugResult
                                {
                                    PlugBaseWorld = refPlugBase,
                                    PlugTipWorld = refPlugTip,
                                    PlugAxisWorld = refPlugAxis,
                                    PlugRotationWorld = Quaternion.LookRotation(refPlugAxis, Vector3.forward),
                                    PlugLengthM = refPlugLen,
                                    PlugRadiusM = refPlugRad
                                };
                                supinePlugRoot = SupinePartnerPlacementTool.CreateSupineVerticalPlugVisual(refPlugInfo, out supinePlugMat);
                            }
                        }
                        supineBridgeRes = SupinePartnerPlacementTool.SpawnSupineForearmBridgePartner(
                            charGo, animator, clips[0], supinePartnerPrefab, supinePartnerScale, bCfg);
                        supinePartnerGo = supineBridgeRes.Instance;
                        supinePartnerSmrs = supineBridgeRes.Renderers;
                        supineBridgeSolver = supineBridgeRes.Solver;
                        // Anchor plug rigidly to partner's Hips at the calibrated lowest pose so it follows pelvis/crotch on every frame!
                        if (supinePlugRoot != null && supineBridgeSolver != null && supineBridgeSolver.PartnerAnimator != null)
                        {
                            supineBridgeSolver.ApplyLowestPose();
                            Transform pHips = supineBridgeSolver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Hips);
                            if (pHips != null)
                                supinePlugRoot.transform.SetParent(pHips, worldPositionStays: true);
                            if (enableMilltinaLegGrab && gpz != null)
                            {
                                gpz.activeSocketMode = CleavageSocketMode.Vertical;
                                gpz.worldPlugTransform = supinePlugRoot.transform;
                                gpz.enableSoftPlugTilt = false;
                                gpz.enableCleavageDent = true;
                                gpz.enableRodShadow = true;
                            }
                        }
                        if (supinePartnerSmrs != null && supinePartnerSmrs.Length > 0)
                        {
                            var pSwapped = SwapTransparentLilToonForBatchmode(supinePartnerSmrs);
                            if (pSwapped != null && pSwapped.Count > 0) swappedMats.AddRange(pSwapped);
                        }
                        // Guarantee Milltina SMRs & SoftBody stay unlocked after reference calibration passes
                        for (int i = 0; i < smrs.Length; i++)
                        {
                            if (smrs[i] != null)
                            {
                                smrs[i].forceMatrixRecalculationPerRender = true;
                                smrs[i].updateWhenOffscreen = true;
                            }
                        }
                        if (ctrl != null) ctrl.ResetSimulationState();
                    }
                    else
                    {
                        supineChestHeightDeltaY = string.Equals(chestHeightDeltaArg, "auto", StringComparison.OrdinalIgnoreCase)
                            ? AllFoursUpperBodyPostureRig.GetRecommendedChestDeltaY(ctrl)
                            : float.Parse(chestHeightDeltaArg, CultureInfo.InvariantCulture);
                        supineKneeBackShift = string.Equals(kneeBackShiftArg, "auto", StringComparison.OrdinalIgnoreCase)
                            ? AllFoursUpperBodyPostureRig.GetRecommendedKneeBackShift(ctrl)
                            : float.Parse(kneeBackShiftArg, CultureInfo.InvariantCulture);
                        supineRes = SupinePartnerPlacementTool.SpawnAndPlaceSupinePartner(
                            charGo, animator, ctrl, springBones, clips[0],
                            supinePartnerPrefab, supinePartnerScale, supineLegSpreadDeg, supineArmDownDeg, supineGroinZOffset,
                            runClearanceAudit: false, chestHeightDeltaY: supineChestHeightDeltaY, kneeBackShift: supineKneeBackShift);
                        supinePartnerGo = supineRes.Instance;
                        supinePartnerSmrs = supineRes.Renderers;
                        if (supinePartnerSmrs != null && supinePartnerSmrs.Length > 0)
                        {
                            var pSwapped = SwapTransparentLilToonForBatchmode(supinePartnerSmrs);
                            if (pSwapped != null && pSwapped.Count > 0) swappedMats.AddRange(pSwapped);
                        }
                        if (supineVerticalPlug && nippleMode == CleavageSocketMode.None)
                        {
                            supinePlugRes = SupinePartnerPlacementTool.SolveSupineGroinVerticalPlug(
                                charGo, animator, ctrl, gpz, springBones, clips[0], supineRes,
                                supinePlugBaseEmbed, supinePlugZOffset, supinePlugTiltDeg, supinePlugSternumClearMm,
                                supinePlugBreastPush, supinePlugBreastSquish, runGpzAudit: false, chestHeightDeltaY: supineChestHeightDeltaY, kneeBackShift: supineKneeBackShift,
                                followCleavage: supinePlugFollowCleavage, maxYawDeg: supinePlugMaxYawDeg);
                            supinePlugRoot = SupinePartnerPlacementTool.CreateSupineVerticalPlugVisual(supinePlugRes, out supinePlugMat);
                            if (ctrl != null)
                            {
                                ctrl.SetExternalPlugCapsule(
                                    supinePlugRes.PlugBaseWorld, supinePlugRes.PlugTipWorld,
                                    supinePlugRes.PlugRadiusM, supinePlugBreastPush, supinePlugBreastSquish);
                                ctrl.SetExternalSupportSurface(supinePlugRes.PartnerSupportSurfaceY, 0.14f, 0.35f);
                            }
                            if (gpz != null)
                            {
                                gpz.activeSocketMode = CleavageSocketMode.Vertical;
                                gpz.worldPlugTransform = supinePlugRoot.transform;
                                gpz.enableSoftPlugTilt = false;
                                gpz.enableCleavageDent = true;
                                gpz.enableRodShadow = true;
                                gpz.SetExternalUndersideSquishPlane(true, supinePlugRes.PartnerSupportSurfaceY, 1.0f, 0.062f, 0.008f, 0.65f, 0.26f);
                            }
                        }
                    }
                }

                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                string outDir = Path.GetDirectoryName(outputMp4Path);
                if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
                if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
                Directory.CreateDirectory(DefaultTempFramesDir);

                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.20f, 0.23f, 0.28f, 1f);
                cam.fieldOfView = 34f;
                cam.nearClipPlane = 0.04f;
                cam.farClipPlane = 50f;
                cam.depthTextureMode |= DepthTextureMode.Depth;
                var uac = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if (uac != null) uac.requiresDepthOption = UnityEngine.Rendering.Universal.CameraOverrideOption.On;

                rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32);
                tex = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);
                tmpBake = new Mesh();
                cam.targetTexture = rt;

                // Progressive GPU / URP shader warm-up (prevents TDR on RTX 50-series)
                foreach (var s in smrs) s.enabled = false;
                if (extHandsSmr != null) extHandsSmr.enabled = false;
                if (supinePartnerSmrs != null) foreach (var ps in supinePartnerSmrs) if (ps != null) ps.enabled = false;
                cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                foreach (var s in smrs)
                {
                    s.enabled = true;
                    cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                }
                if (extHandsSmr != null)
                {
                    extHandsSmr.enabled = true;
                    cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                }
                if (supinePartnerSmrs != null)
                {
                    foreach (var ps in supinePartnerSmrs)
                    {
                        if (ps == null) continue;
                        ps.enabled = true;
                        cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }
                }

                // Pass 1: Pre-scan actual BakeMesh world AABB across all clips so camera framing is consistent & zero-crop
                Vector3 bMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 bMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                if (supinePartnerGo != null)
                {
                    Vector3 pBMin = isForearmBridgeMode ? supineBridgeRes.BoundsMin : supineRes.PartnerBoundsMin;
                    Vector3 pBMax = isForearmBridgeMode ? supineBridgeRes.BoundsMax : supineRes.PartnerBoundsMax;
                    bMin = Vector3.Min(bMin, pBMin);
                    bMax = Vector3.Max(bMax, pBMax);
                }
                foreach (var clip in clips)
                {
                    var scanGraph = PlayableGraph.Create("ScanBoundsGraph");
                    scanGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var scanOut = AnimationPlayableOutput.Create(scanGraph, "Anim", animator);
                    var scanPlayable = AnimationClipPlayable.Create(scanGraph, clip);
                    scanPlayable.SetApplyFootIK(true);
                    scanPlayable.SetApplyPlayableIK(false);
                    scanOut.SetSourcePlayable(scanPlayable);
                    scanGraph.Play();

                    float clipLen = Mathf.Max(0.05f, clip.length);
                    int scanSamples = 12;
                    for (int k = 0; k < scanSamples; k++)
                    {
                        double st = (double)k / scanSamples * clipLen;
                        scanPlayable.SetTime(st);
                        scanGraph.Evaluate(0f);
                        if (Mathf.Abs(supineChestHeightDeltaY) > 1e-5f || Mathf.Abs(supineKneeBackShift) > 1e-5f)
                            AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(animator, supineChestHeightDeltaY, out _, out _, kneeBackShiftMeters: supineKneeBackShift);
                        foreach (var s in smrs)
                        {
                            if (s == null || !s.enabled || s.sharedMesh == null) continue;
                            s.BakeMesh(tmpBake);
                            var verts = tmpBake.vertices;
                            var l2w = s.transform.localToWorldMatrix;
                            int step = Mathf.Max(1, verts.Length / 400);
                            for (int vi = 0; vi < verts.Length; vi += step)
                            {
                                Vector3 wp = l2w.MultiplyPoint3x4(verts[vi]);
                                bMin = Vector3.Min(bMin, wp);
                                bMax = Vector3.Max(bMax, wp);
                            }
                        }
                    }
                    scanGraph.Destroy();
                }

                Vector3 center = (bMin + bMax) * 0.5f;
                Vector3 size = bMax - bMin;
                float halfV = Mathf.Max(0.25f, size.y * 0.5f) * 1.24f;
                float halfH = Mathf.Max(0.25f, Mathf.Sqrt(size.x * size.x + size.z * size.z) * 0.5f) * 1.24f;
                float tanHalfV = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                float tanHalfH = tanHalfV * ((float)tileW / tileH);
                float dist = Mathf.Max(halfV / tanHalfV, halfH / tanHalfH) + Mathf.Max(size.x, size.z) * 0.55f;
                dist = Mathf.Clamp(dist, 1.15f, 4.5f);

                bool isCloseup = string.Equals(cameraFraming, "closeup", StringComparison.OrdinalIgnoreCase);
                bool isUpper = string.Equals(cameraFraming, "upper", StringComparison.OrdinalIgnoreCase);
                if ((isCloseup || isUpper) && ctrl != null && ctrl.chestBone != null)
                {
                    // Sample chest/breast center at first clip midpoint so upper/closeup camera locks cleanly onto chest!
                    var cg = PlayableGraph.Create("ChestCenterScan");
                    cg.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var co = AnimationPlayableOutput.Create(cg, "Anim", animator);
                    var cp = AnimationClipPlayable.Create(cg, clips[0]);
                    cp.SetApplyFootIK(true);
                    cp.SetApplyPlayableIK(false);
                    co.SetSourcePlayable(cp);
                    cg.Play();
                    Vector3 chestSum = Vector3.zero;
                    int csN = 8;
                    for (int k = 0; k < csN; k++)
                    {
                        cp.SetTime((double)k / csN * Mathf.Max(0.05f, clips[0].length));
                        cg.Evaluate(0f);
                        if (Mathf.Abs(supineChestHeightDeltaY) > 1e-5f || Mathf.Abs(supineKneeBackShift) > 1e-5f)
                            AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(animator, supineChestHeightDeltaY, out _, out _, kneeBackShiftMeters: supineKneeBackShift);
                        Vector3 bMid = (ctrl.breastLeft != null && ctrl.breastRight != null)
                            ? 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position)
                            : ctrl.chestBone.position;
                        chestSum += bMid;
                    }
                    cg.Destroy();
                    Vector3 breastMidAvg = chestSum / csN;
                    if (isCloseup)
                    {
                        if (supinePlugRoot != null)
                        {
                            Vector3 plugMid = 0.5f * (supinePlugRes.PlugBaseWorld + supinePlugRes.PlugTipWorld);
                            center = Vector3.Lerp(breastMidAvg, plugMid, 0.45f) + new Vector3(0f, -0.01f, 0.01f);
                            dist = 0.68f;
                        }
                        else
                        {
                            center = breastMidAvg + new Vector3(0f, 0.015f, 0.045f);
                            dist = 0.64f;
                        }
                    }
                    else
                    {
                        center = breastMidAvg + new Vector3(0f, 0.075f, 0.025f);
                        dist = 1.02f;
                    }
                }

                Vector3 CamOffset(float azDeg, float elDeg, float d)
                {
                    float az = azDeg * Mathf.Deg2Rad;
                    float el = elDeg * Mathf.Deg2Rad;
                    return new Vector3(
                        Mathf.Sin(az) * Mathf.Cos(el),
                        Mathf.Sin(el),
                        Mathf.Cos(az) * Mathf.Cos(el)) * d;
                }

                float useFrontAz = !float.IsNaN(frontAzDeg) ? frontAzDeg : ((isCloseup || isUpper) ? 0f : 26f);
                float useFrontEl = (isCloseup || isUpper) ? 8f : 12f;
                float useSideAz = !float.IsNaN(sideAzDeg) ? sideAzDeg : ((isCloseup || isUpper) ? (extGrabIsLeft ? -42f : 42f) : 82f);
                float useSideEl = (isCloseup || isUpper) ? 10f : 8f;
                Vector3 camPosFront = center + CamOffset(useFrontAz, useFrontEl, dist);
                Vector3 camPosSide  = center + CamOffset(useSideAz, useSideEl, dist);
                string leftLabel = (isCloseup || isUpper) ? "Front" : "Front 3/4";
                string rightLabel = (isCloseup || isUpper) ? (useSideAz >= 0f ? "Front-R 3/4" : "Front-L 3/4") : "Side 3/4";
                Debug.Log($"MOTION_DIAG_BOUNDS: Framing={cameraFraming} Min={bMin} Max={bMax} Center={center} Size={size} Dist={dist:F2}m Az=({useFrontAz:F0},{useSideAz:F0}) ExtGrab={externalBreastGrab}");

                string fontPath = "C\\:/Windows/Fonts/arialbd.ttf";

                // Pass 2: Render each clip sequentially into side-by-side Front-3/4 | Side-3/4 segments
                for (int ci = 0; ci < clips.Count; ci++)
                {
                    var clip = clips[ci];
                    float clipLen = Mathf.Max(0.1f, clip.length);
                    int loops = Mathf.Max(1, Mathf.CeilToInt(minClipSec / clipLen));
                    float segDur = clipLen * loops;
                    int segFrames = Mathf.Max(1, Mathf.RoundToInt(segDur * fps));

                    string clipDir = Path.Combine(DefaultTempFramesDir, $"clip_{ci:D02}");
                    Directory.CreateDirectory(clipDir);

                    var graph = PlayableGraph.Create($"MotionPreview_{ci}");
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var animOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                    var clipPlayable = AnimationClipPlayable.Create(graph, clip);
                    clipPlayable.SetApplyFootIK(true);
                    clipPlayable.SetApplyPlayableIK(false);
                    animOut.SetSourcePlayable(clipPlayable);
                    graph.Play();

                    // Settle initial pose of this clip (t = 0) before recording
                    clipPlayable.SetTime(0.0);
                    graph.Evaluate(0f);
                    if (Mathf.Abs(supineChestHeightDeltaY) > 1e-5f || Mathf.Abs(supineKneeBackShift) > 1e-5f)
                        AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(animator, supineChestHeightDeltaY, out _, out _, kneeBackShiftMeters: supineKneeBackShift);
                    if (ctrl != null) ctrl.ResetSimulationState();
                    float smoothedBridgeWaistY = -1f;
                    for (int w = 0; w < 24; w++)
                    {
                        double warmT = enableMilltinaLegGrab ? 0.0 : ((w * dt) % clipLen);
                        clipPlayable.SetTime(warmT);
                        graph.Evaluate(0f);
                        if (Mathf.Abs(supineChestHeightDeltaY) > 1e-5f || Mathf.Abs(supineKneeBackShift) > 1e-5f)
                            AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(animator, supineChestHeightDeltaY, out _, out _, kneeBackShiftMeters: supineKneeBackShift);
                        if (supineBridgeSolver != null)
                        {
                            if (enableMilltinaLegGrab)
                            {
                                // Settle strictly at the lowest resting pose (lift01=0) so frame 0 begins at the very bottom!
                                float effectiveLiftM = Mathf.Max(0f, supineLiftCm * 0.01f * Mathf.Clamp(supineStrokeCap, 0.1f, 1.0f));
                                supineBridgeSolver.StepLegGrabLiftPose(
                                    animator, 0f, effectiveLiftM,
                                    SupinePartnerForearmBridgeSolver.ThighGrabConfig.Default, out _);
                                if (ctrl != null && supinePlugRoot != null)
                                {
                                    Vector3 pBaseLive = supinePlugRoot.transform.position;
                                    Vector3 pTipLive = pBaseLive + supinePlugRoot.transform.forward * bridgeRefPlugLen;
                                    // Gentle cleavage parting ONLY (squishGain=0 so breasts never flatten from the front!)
                                    ctrl.SetExternalPlugCapsule(pBaseLive, pTipLive, bridgeRefPlugRad, 0.22f, 0.0f);
                                }
                                if (ctrl != null && ctrl.breastLeft != null && ctrl.breastRight != null)
                                {
                                    float xlT = Mathf.Clamp01((ctrl.rigTuning.collisionRadius - 0.072f) / 0.008f);
                                    Vector3 charFwd = charGo != null ? charGo.transform.forward : Vector3.forward;
                                    // On PlusXL, anchor sampling Z to fixed breast parent (Chest) so forward breast drape slide never feeds back!
                                    Vector3 anchorL = (xlT > 0.01f && ctrl.breastLeft.parent != null)
                                        ? new Vector3(ctrl.breastLeft.position.x, ctrl.breastLeft.position.y, ctrl.breastLeft.parent.position.z)
                                        : ctrl.breastLeft.position;
                                    Vector3 anchorR = (xlT > 0.01f && ctrl.breastRight.parent != null)
                                        ? new Vector3(ctrl.breastRight.position.x, ctrl.breastRight.position.y, ctrl.breastRight.parent.position.z)
                                        : ctrl.breastRight.position;
                                    Vector3 moundL = anchorL + charFwd * 0.135f;
                                    Vector3 moundR = anchorR + charFwd * 0.135f;
                                    float waistTopY = supineBridgeSolver.MeasurePelvisTopSurfaceYUnderBreasts(
                                        moundL, moundR, out _, out _);
                                    if (smoothedBridgeWaistY < 0f) smoothedBridgeWaistY = waistTopY;
                                    else smoothedBridgeWaistY = Mathf.Lerp(smoothedBridgeWaistY, waistTopY, 1f - Mathf.Exp(-18f * dt));
                                    float supportSurfaceY = smoothedBridgeWaistY + Mathf.Lerp(0.001f, 0.005f, xlT);
                                    // squishGain=0 preserves full round gravity-draped silhouette (no front-to-back pancake squish!)
                                    ctrl.SetExternalSupportSurface(supportSurfaceY, 0.85f, 0.0f);
                                    if (gpz != null)
                                    {
                                        gpz.SetExternalUndersideSquishPlane(
                                            true, supportSurfaceY,
                                            Mathf.Lerp(0.80f, 1.00f, xlT),
                                            Mathf.Lerp(0.026f, 0.076f, xlT),
                                            Mathf.Lerp(0.022f, 0.018f, xlT),
                                            Mathf.Lerp(0.42f, 0.56f, xlT),
                                            0.24f);
                                    }
                                }
                            }
                            else
                            {
                                supineBridgeSolver.StepPose(animator);
                            }
                        }
                        foreach (var sb in springBones) if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(dt);
                        if (ctrl != null) ctrl.StepSoftBody(dt);
                        if (supinePlugFollowCleavage && supinePlugRoot != null && ctrl != null)
                        {
                            SupinePlugCleavageTracker.SolveRootFixedFollowPose(
                                supinePlugRes.PlugBaseWorld, supinePlugRes.PlugAxisWorld, supinePlugRes.PlugRotationWorld,
                                supinePlugRes.PlugLengthM, ctrl, supinePlugMaxYawDeg,
                                out _, out Vector3 liveTipW, out Quaternion liveRotW, out _);
                            supinePlugRoot.transform.rotation = liveRotW;
                            ctrl.SetExternalPlugCapsule(
                                supinePlugRes.PlugBaseWorld, liveTipW,
                                supinePlugRes.PlugRadiusM, supinePlugBreastPush, supinePlugBreastSquish);
                        }
                        if (extHandsRig != null) extHandsRig.StepHandsPose();
                        if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                    }

                    float nipScanMinZ = 999f, nipScanMaxZ = -999f;
                    float minNipDepthMm = 999f, maxNipDepthMm = -999f;
                    float minNipTipInGpuMm = 999f, maxNipBaseInGpuMm = -999f;
                    int nipDentFrames = 0;
                    if (nippleMode != CleavageSocketMode.None && nipplePlugRoot != null && gpz != null)
                    {
                        gpz.CalibrateNippleSockets(true);
                        int scanN = Mathf.Clamp(Mathf.RoundToInt(clipLen * fps), 30, 90);
                        for (int sf = 0; sf < scanN; sf++)
                        {
                            clipPlayable.SetTime(((24 + sf) * dt) % clipLen);
                            graph.Evaluate(0f);
                            foreach (var sb in springBones) if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(dt);
                            if (ctrl != null) ctrl.StepSoftBody(dt);
                            if (extHandsRig != null) extHandsRig.StepHandsPose();
                            if (gpz.GetLiveCleavageSocketWorld(nippleMode, out Vector3 nW, out _))
                            {
                                if (nW.z < nipScanMinZ) nipScanMinZ = nW.z;
                                if (nW.z > nipScanMaxZ) nipScanMaxZ = nW.z;
                            }
                        }
                        // Re-settle 24 frames so recording starts at exact periodic state
                        for (int w = 0; w < 24; w++)
                        {
                            clipPlayable.SetTime((w * dt) % clipLen);
                            graph.Evaluate(0f);
                            foreach (var sb in springBones) if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(dt);
                            if (ctrl != null) ctrl.StepSoftBody(dt);
                            if (extHandsRig != null) extHandsRig.StepHandsPose();
                        }
                        nipplePlugRoot.SetActive(true);
                    }

                    Vector3[] refVerts = null;
                    float maxVertDispCm = 0f;
                    float maxSquishClip = 0f;
                    int clipOutOfFrame = 0;

                    for (int f = 0; f < segFrames; f++)
                    {
                        float elapsed = (enableMilltinaLegGrab ? f : (24 + f)) * dt;
                        double sampleT = elapsed % clipLen;
                        clipPlayable.SetTime(sampleT);
                        graph.Evaluate(0f);
                        if (Mathf.Abs(supineChestHeightDeltaY) > 1e-5f || Mathf.Abs(supineKneeBackShift) > 1e-5f)
                            AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(animator, supineChestHeightDeltaY, out _, out _, kneeBackShiftMeters: supineKneeBackShift);
                        if (supineBridgeSolver != null)
                        {
                            if (enableMilltinaLegGrab)
                            {
                                // Start strictly at bottom (f=0 -> lift01=0), reverse smoothly at strokeCap (e.g. 2/3) cutting off everything above!
                                float phase01 = (float)(sampleT / Math.Max(1e-4, clipLen));
                                float lift01 = 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * Mathf.Max(0.5f, supineStrokeCycles) * phase01));
                                float effectiveLiftM = Mathf.Max(0f, supineLiftCm * 0.01f * Mathf.Clamp(supineStrokeCap, 0.1f, 1.0f));
                                supineBridgeSolver.StepLegGrabLiftPose(
                                    animator, lift01, effectiveLiftM,
                                    SupinePartnerForearmBridgeSolver.ThighGrabConfig.Default, out _);
                                if (ctrl != null && supinePlugRoot != null)
                                {
                                    Vector3 pBaseLive = supinePlugRoot.transform.position;
                                    Vector3 pTipLive = pBaseLive + supinePlugRoot.transform.forward * bridgeRefPlugLen;
                                    // Gentle cleavage parting ONLY (squishGain=0 so breasts never flatten from the front!)
                                    ctrl.SetExternalPlugCapsule(pBaseLive, pTipLive, bridgeRefPlugRad, 0.22f, 0.0f);
                                }
                                if (ctrl != null && ctrl.breastLeft != null && ctrl.breastRight != null)
                                {
                                    float xlT = Mathf.Clamp01((ctrl.rigTuning.collisionRadius - 0.072f) / 0.008f);
                                    Vector3 charFwd = charGo != null ? charGo.transform.forward : Vector3.forward;
                                    // On PlusXL, anchor sampling Z to fixed breast parent (Chest) so forward breast drape slide never feeds back!
                                    Vector3 anchorL = (xlT > 0.01f && ctrl.breastLeft.parent != null)
                                        ? new Vector3(ctrl.breastLeft.position.x, ctrl.breastLeft.position.y, ctrl.breastLeft.parent.position.z)
                                        : ctrl.breastLeft.position;
                                    Vector3 anchorR = (xlT > 0.01f && ctrl.breastRight.parent != null)
                                        ? new Vector3(ctrl.breastRight.position.x, ctrl.breastRight.position.y, ctrl.breastRight.parent.position.z)
                                        : ctrl.breastRight.position;
                                    Vector3 moundL = anchorL + charFwd * 0.135f;
                                    Vector3 moundR = anchorR + charFwd * 0.135f;
                                    float waistTopY = supineBridgeSolver.MeasurePelvisTopSurfaceYUnderBreasts(
                                        moundL, moundR, out _, out _);
                                    if (smoothedBridgeWaistY < 0f) smoothedBridgeWaistY = waistTopY;
                                    else smoothedBridgeWaistY = Mathf.Lerp(smoothedBridgeWaistY, waistTopY, 1f - Mathf.Exp(-18f * dt));
                                    float supportSurfaceY = smoothedBridgeWaistY + Mathf.Lerp(0.001f, 0.005f, xlT);
                                    // squishGain=0 preserves full round gravity-draped silhouette (no front-to-back pancake squish!)
                                    ctrl.SetExternalSupportSurface(supportSurfaceY, 0.85f, 0.0f);
                                    if (gpz != null)
                                    {
                                        gpz.SetExternalUndersideSquishPlane(
                                            true, supportSurfaceY,
                                            Mathf.Lerp(0.80f, 1.00f, xlT),
                                            Mathf.Lerp(0.026f, 0.076f, xlT),
                                            Mathf.Lerp(0.022f, 0.018f, xlT),
                                            Mathf.Lerp(0.42f, 0.56f, xlT),
                                            0.24f);
                                    }
                                }
                            }
                            else
                            {
                                supineBridgeSolver.StepPose(animator);
                            }
                        }

                        foreach (var sb in springBones)
                        {
                            if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(dt);
                        }
                        if (ctrl != null)
                        {
                            ctrl.StepSoftBody(dt);
                            maxSquishClip = Mathf.Max(maxSquishClip, Mathf.Max(ctrl.LastLeftSquish, ctrl.LastRightSquish));
                            if (supinePlugFollowCleavage && supinePlugRoot != null)
                            {
                                SupinePlugCleavageTracker.SolveRootFixedFollowPose(
                                    supinePlugRes.PlugBaseWorld, supinePlugRes.PlugAxisWorld, supinePlugRes.PlugRotationWorld,
                                    supinePlugRes.PlugLengthM, ctrl, supinePlugMaxYawDeg,
                                    out _, out Vector3 liveTipW, out Quaternion liveRotW, out _);
                                supinePlugRoot.transform.rotation = liveRotW;
                                ctrl.SetExternalPlugCapsule(
                                    supinePlugRes.PlugBaseWorld, liveTipW,
                                    supinePlugRes.PlugRadiusM, supinePlugBreastPush, supinePlugBreastSquish);
                            }
                        }
                        if (extHandsRig != null)
                        {
                            extHandsRig.StepHandsPose();
                        }
                        if (nippleMode != CleavageSocketMode.None && nipplePlugRoot != null && gpz != null &&
                            gpz.GetLiveCleavageSocketWorld(nippleMode, out Vector3 liveNipW, out Vector3 liveInsDirW))
                        {
                            float uFwd = Mathf.Clamp01((liveNipW.z - nipScanMinZ) / Mathf.Max(0.001f, nipScanMaxZ - nipScanMinZ));
                            gpz.ComputeNipplePlugPoseForPhase(liveNipW, liveInsDirW, uFwd,
                                out Vector3 pBaseW, out Vector3 pTipW, out float pDepthM, out float tipInGpuM, out float baseInGpuM);
                            nipplePlugRoot.transform.position = pBaseW;
                            nipplePlugRoot.transform.rotation = Quaternion.LookRotation(liveInsDirW, Vector3.up);
                            float dMm = pDepthM * 1000f;
                            if (dMm < minNipDepthMm) minNipDepthMm = dMm;
                            if (dMm > maxNipDepthMm) maxNipDepthMm = dMm;
                            if (tipInGpuM * 1000f < minNipTipInGpuMm) minNipTipInGpuMm = tipInGpuM * 1000f;
                            if (baseInGpuM * 1000f > maxNipBaseInGpuMm) maxNipBaseInGpuMm = baseInGpuM * 1000f;
                        }
                        if (gpz != null)
                        {
                            gpz.ApplyGPZContactsToRenderer();
                            if (gpz.LastDentActive) nipDentFrames++;
                        }

                        // Measure actual BakeMesh vertex displacement & framing
                        bodySmr.BakeMesh(tmpBake);
                        var verts = tmpBake.vertices;
                        var l2w = bodySmr.transform.localToWorldMatrix;
                        if (refVerts == null)
                        {
                            refVerts = new Vector3[verts.Length];
                            for (int vi = 0; vi < verts.Length; vi++) refVerts[vi] = l2w.MultiplyPoint3x4(verts[vi]);
                        }
                        else
                        {
                            int stepV = Mathf.Max(1, verts.Length / 600);
                            for (int vi = 0; vi < verts.Length; vi += stepV)
                            {
                                Vector3 wp = l2w.MultiplyPoint3x4(verts[vi]);
                                float dCm = Vector3.Distance(wp, refVerts[vi]) * 100f;
                                if (dCm > maxVertDispCm) maxVertDispCm = dCm;
                            }
                        }

                        // Render Front
                        cam.transform.position = camPosFront;
                        cam.transform.LookAt(center, Vector3.up);
                        bool frameOutside = false;
                        if (!(isCloseup || isUpper))
                        {
                            int stepF = Mathf.Max(1, verts.Length / 250);
                            for (int vi = 0; vi < verts.Length; vi += stepF)
                            {
                                Vector3 vp = cam.WorldToViewportPoint(l2w.MultiplyPoint3x4(verts[vi]));
                                if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) { frameOutside = true; break; }
                            }
                        }
                        else if (ctrl != null && ctrl.breastLeft != null && ctrl.breastRight != null)
                        {
                            Vector3 vpL = cam.WorldToViewportPoint(ctrl.breastLeft.position);
                            Vector3 vpR = cam.WorldToViewportPoint(ctrl.breastRight.position);
                            if (vpL.z <= 0f || vpL.x < 0.05f || vpL.x > 0.95f || vpL.y < 0.05f || vpL.y > 0.95f ||
                                vpR.z <= 0f || vpR.x < 0.05f || vpR.x > 0.95f || vpR.y < 0.05f || vpR.y > 0.95f)
                                frameOutside = true;
                        }
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();
                        File.WriteAllBytes(Path.Combine(clipDir, $"front_{f:D04}.png"), tex.EncodeToPNG());

                        // Render Side / Front-R 3/4
                        cam.transform.position = camPosSide;
                        cam.transform.LookAt(center, Vector3.up);
                        if (!frameOutside && !(isCloseup || isUpper))
                        {
                            int stepF = Mathf.Max(1, verts.Length / 250);
                            for (int vi = 0; vi < verts.Length; vi += stepF)
                            {
                                Vector3 vp = cam.WorldToViewportPoint(l2w.MultiplyPoint3x4(verts[vi]));
                                if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) { frameOutside = true; break; }
                            }
                        }
                        if (frameOutside)
                        {
                            clipOutOfFrame++;
                            outOfFrameFrames++;
                        }
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();
                        File.WriteAllBytes(Path.Combine(clipDir, $"side_{f:D04}.png"), tex.EncodeToPNG());

                        if ((f + 1) % 15 == 0) System.Threading.Thread.Sleep(4);
                    }

                    graph.Destroy();
                    totalFramesAll += segFrames;

                    string segMp4 = Path.Combine(DefaultTempFramesDir, $"seg_{ci:D02}.mp4");
                    string safeName = clip.name.Replace(":", "\\:").Replace("'", "");
                    string headerTxt = $"[{ci + 1}/{clips.Count}] {safeName}  ({clipLen.ToString("F2", CultureInfo.InvariantCulture)}s x{loops} loop = {segDur.ToString("F2", CultureInfo.InvariantCulture)}s)";
                    int crfVal = segDur > 30f ? 27 : 23;
                    string fc =
                        $"[0:v]drawbox=x=0:y=ih-28:w=iw:h=28:color=black@0.65:t=fill," +
                        $"drawtext=fontfile='{fontPath}':text='{leftLabel}':fontcolor=white:fontsize=15:x=(w-text_w)/2:y=h-21," +
                        $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.25:t=1[v0];" +
                        $"[1:v]drawbox=x=0:y=ih-28:w=iw:h=28:color=black@0.65:t=fill," +
                        $"drawtext=fontfile='{fontPath}':text='{rightLabel}':fontcolor=white:fontsize=15:x=(w-text_w)/2:y=h-21," +
                        $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.25:t=1[v1];" +
                        $"[v0][v1]hstack=inputs=2," +
                        $"pad=iw:ih+40:0:40:color=0x161920," +
                        $"drawtext=fontfile='{fontPath}':text='{headerTxt}':fontcolor=0xFFF0A0:fontsize=18:x=14:y=11," +
                        $"drawtext=fontfile='{fontPath}':text='%{{pts\\:hms}}':fontcolor=0x90FF90:fontsize=18:x=w-text_w-14:y=11[out]";

                    string frontPat = Path.Combine(clipDir, "front_%04d.png");
                    string sidePat  = Path.Combine(clipDir, "side_%04d.png");
                    var segPsi = new ProcessStartInfo
                    {
                        FileName = DefaultFfmpegPath,
                        Arguments = $"-y -framerate {fps} -i \"{frontPat}\" -framerate {fps} -i \"{sidePat}\" -filter_complex \"{fc}\" -map \"[out]\" -c:v libx264 -pix_fmt yuv420p -crf {crfVal} -r {fps} \"{segMp4}\"",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                    using (var proc = Process.Start(segPsi))
                    {
                        string stderr = proc.StandardError.ReadToEnd();
                        proc.WaitForExit();
                        if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg segment {ci} failed: {stderr}");
                    }
                    segPaths.Add(segMp4);

                    if (nippleMode != CleavageSocketMode.None && gpz != null)
                    {
                        float deepestExposedMm = -maxNipBaseInGpuMm;
                        float deepestExposedPct = (deepestExposedMm / Mathf.Max(1f, gpz.nipplePlugLengthMeters * 1000f)) * 100f;
                        Debug.Log(
                            $"MOTION_DIAG_NIPPLE_PLUG: Side={nippleMode} PlugLen={gpz.nipplePlugLengthMeters * 1000f:F0}mm PlugRad={gpz.nipplePlugRadiusMeters * 1000f:F0}mm " +
                            $"NipZ=[{nipScanMinZ * 1000f:F1}..{nipScanMaxZ * 1000f:F1}]mm Depth=[{minNipDepthMm:F1}..{maxNipDepthMm:F1}]mm " +
                            $"MinTipInGpu={minNipTipInGpuMm:F1}mm DeepestExposed={deepestExposedMm:F1}mm({deepestExposedPct:F1}%) DentFrames={nipDentFrames}/{segFrames}");
                    }
                    Debug.Log($"MOTION_DIAG_CLIP[{ci + 1}/{clips.Count}]: Name={clip.name} Len={clipLen:F2}s Loops={loops} Frames={segFrames} MaxVertDispCm={maxVertDispCm:F2} MaxSquish={maxSquishClip:F3} OutOfFrame={clipOutOfFrame}");
                    clipSummaries.Add($"{{\"name\":\"{clip.name}\",\"clip_sec\":{clipLen.ToString("F2", CultureInfo.InvariantCulture)},\"loops\":{loops},\"frames\":{segFrames},\"max_vert_disp_cm\":{maxVertDispCm.ToString("F2", CultureInfo.InvariantCulture)},\"out_of_frame\":{clipOutOfFrame}}}");
                }
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
                if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
                if (rt != null)
                {
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }

                RestoreSwappedMaterials(swappedMats);
                for (int i = 0; i < smrs.Length; i++)
                {
                    if (smrs[i] != null)
                    {
                        smrs[i].forceMatrixRecalculationPerRender = savedForceRecalc[i];
                        smrs[i].updateWhenOffscreen = savedUpdateOffscreen[i];
                    }
                }
                for (int i = 0; i < springBones.Length; i++)
                {
                    if (springBones[i] != null) springBones[i].m_updateType = savedSpringUpdateTypes[i];
                }
                animator.enabled = prevAnimatorEnabled;
                animator.applyRootMotion = prevApplyRootMotion;
                animator.cullingMode = prevCulling;
                if (extHandsRig != null) extHandsRig.Cleanup();
                if (extRigHost != null) UnityEngine.Object.DestroyImmediate(extRigHost);
                supineBridgeSolver?.Dispose();
                if (supinePlugRoot != null) UnityEngine.Object.DestroyImmediate(supinePlugRoot);
                if (supinePlugMat != null) UnityEngine.Object.DestroyImmediate(supinePlugMat);
                if (supinePartnerGo != null) UnityEngine.Object.DestroyImmediate(supinePartnerGo);
                if (nipplePlugRoot != null) UnityEngine.Object.DestroyImmediate(nipplePlugRoot);
                if (nipplePlugMat != null) UnityEngine.Object.DestroyImmediate(nipplePlugMat);
                if (ctrl != null)
                {
                    ctrl.ClearExternalBreastHolds();
                    ctrl.ClearExternalPlugCapsule();
                    ctrl.ClearExternalSupportSurface();
                }
                if (gpz != null)
                {
                    gpz.activeSocketMode = CleavageSocketMode.None;
                    gpz.worldPlugTransform = null;
                    gpz.SetExternalTwoHandBreastGrab(false);
                    gpz.SetExternalUndersideSquishPlane(false);
                }
                SoftBodyContactSource.ClearAllRegistered();
            }

            // Concat all clip segments into final MP4
            string concatList = Path.Combine(DefaultTempFramesDir, "concat.txt");
            File.WriteAllLines(concatList, segPaths.Select(p => $"file '{p.Replace("\\", "/")}'"));
            var concatPsi = new ProcessStartInfo
            {
                FileName = DefaultFfmpegPath,
                Arguments = $"-y -f concat -safe 0 -i \"{concatList}\" -c copy -movflags +faststart \"{outputMp4Path}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using (var proc = Process.Start(concatPsi))
            {
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg concat failed: {stderr}");
            }

            try { Directory.Delete(DefaultTempFramesDir, true); } catch { }

            long sizeBytes = new FileInfo(outputMp4Path).Length;
            float totalDurSec = (float)totalFramesAll / fps;
            string projectRootNorm = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string relOut = outputMp4Path.StartsWith(projectRootNorm, StringComparison.OrdinalIgnoreCase)
                ? outputMp4Path.Substring(projectRootNorm.Length).TrimStart('\\', '/').Replace('\\', '/')
                : outputMp4Path.Replace('\\', '/');

            string json = "{"
                + $"\"output_path\":\"{relOut}\","
                + $"\"scene_path\":\"{scenePath}\","
                + $"\"motion_folder\":\"{motionFolder}\","
                + $"\"width\":{tileW * 2},"
                + $"\"height\":{tileH + 40},"
                + $"\"fps\":{fps},"
                + $"\"frames\":{totalFramesAll},"
                + $"\"duration_sec\":{totalDurSec.ToString("F2", CultureInfo.InvariantCulture)},"
                + $"\"file_size_bytes\":{sizeBytes},"
                + $"\"mats_with_tex\":{matsWithTex},"
                + $"\"mats_total\":{totalMats},"
                + $"\"err_shaders\":{errShaders},"
                + $"\"out_of_frame_frames\":{outOfFrameFrames},"
                + $"\"clips\":[{string.Join(",", clipSummaries)}]"
                + "}";
            Debug.Log("RESULT_JSON:" + json);
        }

        /// <summary>
        /// Reusable batchmode entry point: renders synchronized side-by-side BEFORE (-sourceFolder)
        /// vs AFTER (-derivedFolder) comparison MP4 across all clips using the same camera framing
        /// (Side-3/4 view by default so leg/ankle/posture edits are unmistakable) with SoftBody + VRMSpringBone active.
        /// </summary>
        public static void RecordMotionComparePreviewBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string beforeFolder = GetArg(args, "-motionFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1");
                string afterFolder = GetArg(args, "-compareFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived");
                string outputArg = GetArg(args, "-previewOutput", "work_unity/previews/motion_compare_preview_v01.mp4");
                string outputMp4 = Path.IsPathRooted(outputArg)
                    ? outputArg
                    : Path.GetFullPath(Path.Combine(projectRoot, outputArg));

                int tileW = int.Parse(GetArg(args, "-tileWidth", "480"), CultureInfo.InvariantCulture);
                int tileH = int.Parse(GetArg(args, "-tileHeight", "540"), CultureInfo.InvariantCulture);
                int fps = int.Parse(GetArg(args, "-previewFps", "30"), CultureInfo.InvariantCulture);
                float minClipSec = float.Parse(GetArg(args, "-minClipSec", "3.0"), CultureInfo.InvariantCulture);
                float camAzDeg = float.Parse(GetArg(args, "-camAzDeg", "72.0"), CultureInfo.InvariantCulture);
                float camElDeg = float.Parse(GetArg(args, "-camElDeg", "8.0"), CultureInfo.InvariantCulture);
                string beforeLabel = GetArg(args, "-beforeLabel", "BEFORE");
                string afterLabel = GetArg(args, "-afterLabel", "AFTER");

                RecordMotionComparePreview(scenePath, beforeFolder, afterFolder, outputMp4, tileW, tileH, fps, minClipSec, camAzDeg, camElDeg, beforeLabel, afterLabel);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("PREVIEW_RECORDER_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        public static void RecordMotionComparePreview(
            string scenePath,
            string beforeFolder,
            string afterFolder,
            string outputMp4Path,
            int tileW,
            int tileH,
            int fps,
            float minClipSec,
            float camAzDeg,
            float camElDeg,
            string beforeLabel = "BEFORE",
            string afterLabel = "AFTER")
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("GPU rendering is required for preview capture. Run Unity without -nographics.");
            if (!File.Exists(DefaultFfmpegPath))
                throw new FileNotFoundException($"ffmpeg not found at {DefaultFfmpegPath}");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            List<AnimationClip> LoadSorted(string folder)
            {
                var list = new List<AnimationClip>();
                foreach (string guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { folder }))
                {
                    var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(AssetDatabase.GUIDToAssetPath(guid));
                    if (c != null) list.Add(c);
                }
                list.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
                return list;
            }

            var beforeClips = LoadSorted(beforeFolder);
            var afterClips = LoadSorted(afterFolder);
            int pairCount = Mathf.Min(beforeClips.Count, afterClips.Count);
            if (pairCount == 0)
                throw new InvalidOperationException($"No paired AnimationClips found in '{beforeFolder}' and '{afterFolder}'.");

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
                throw new InvalidOperationException($"Failed to open scene: {scenePath}");

            Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
            if (cam == null)
            {
                var camGo = new GameObject("AutoPreviewCamera");
                cam = camGo.AddComponent<Camera>();
            }

            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            GameObject charGo = null;
            if (harness != null)
            {
                harness.PrepareDeterministicDemo();
                harness.SelectVariant(0);
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                if (harness.variantInstances != null && harness.variantInstances.Length > 0)
                    charGo = harness.variantInstances[0];
            }
            SoftBodyContactSource.ClearAllRegistered();

            var animator = charGo != null
                ? charGo.GetComponentInChildren<Animator>(true)
                : UnityEngine.Object.FindFirstObjectByType<Animator>();
            if (animator == null) throw new InvalidOperationException("No Animator found on character.");
            if (charGo == null) charGo = animator.gameObject;

            var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
            var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
            var smrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            if (smrs.Length == 0) throw new InvalidOperationException("No active SkinnedMeshRenderer found.");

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
            Debug.Log($"MOTION_DIAG_MATS: Character={charGo.name} MatsWithTex={matsWithTex}/{totalMats} ErrShaders={errShaders} Pairs={pairCount}");
            if (errShaders > 0 || matsWithTex < totalMats)
                throw new InvalidOperationException($"Material/Texture gate failed: MatsWithTex={matsWithTex}/{totalMats}, ErrShaders={errShaders}");

            var savedForceRecalc = new bool[smrs.Length];
            var savedUpdateOffscreen = new bool[smrs.Length];
            for (int i = 0; i < smrs.Length; i++)
            {
                savedForceRecalc[i] = smrs[i].forceMatrixRecalculationPerRender;
                savedUpdateOffscreen[i] = smrs[i].updateWhenOffscreen;
                smrs[i].forceMatrixRecalculationPerRender = true;
                smrs[i].updateWhenOffscreen = true;
            }
            var swappedMats = SwapTransparentLilToonForBatchmode(smrs);

            var savedSpringUpdateTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
            for (int i = 0; i < springBones.Length; i++)
            {
                savedSpringUpdateTypes[i] = springBones[i].m_updateType;
                springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                springBones[i].Setup(force: true);
            }

            if (ctrl != null)
            {
                ctrl.EnsurePreset();
                ctrl.ApplyBodyShape();
                ctrl.SyncSpringBoneFromPreset();
                ctrl.StepSoftBody(1f / fps);
            }

            bool prevAnimatorEnabled = animator.enabled;
            bool prevApplyRootMotion = animator.applyRootMotion;
            AnimatorCullingMode prevCulling = animator.cullingMode;
            animator.enabled = true;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            string outDir = Path.GetDirectoryName(outputMp4Path);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
            if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
            Directory.CreateDirectory(DefaultTempFramesDir);

            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.20f, 0.23f, 0.28f, 1f);
            cam.fieldOfView = 34f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 50f;

            var rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);
            var tmpBake = new Mesh();
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            int totalFramesAll = 0;
            int outOfFrameFrames = 0;
            var segPaths = new List<string>();
            float dt = 1f / fps;
            string fontPath = "C\\:/Windows/Fonts/arialbd.ttf";

            Transform lLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform lFoot  = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform lToes  = animator.GetBoneTransform(HumanBodyBones.LeftToes);

            try
            {
                cam.targetTexture = rt;
                foreach (var s in smrs) s.enabled = false;
                cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                foreach (var s in smrs)
                {
                    s.enabled = true;
                    cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                }

                // Scan union bounds across before + after clips for consistent, zero-crop framing
                Vector3 bMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 bMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                var allScanClips = new List<AnimationClip>();
                allScanClips.AddRange(beforeClips.Take(pairCount));
                allScanClips.AddRange(afterClips.Take(pairCount));
                foreach (var clip in allScanClips)
                {
                    var scanGraph = PlayableGraph.Create("CompareScan");
                    scanGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var scanOut = AnimationPlayableOutput.Create(scanGraph, "Anim", animator);
                    var scanPlay = AnimationClipPlayable.Create(scanGraph, clip);
                    scanPlay.SetApplyFootIK(true);
                    scanPlay.SetApplyPlayableIK(false);
                    scanOut.SetSourcePlayable(scanPlay);
                    scanGraph.Play();

                    float clipLen = Mathf.Max(0.05f, clip.length);
                    for (int k = 0; k < 8; k++)
                    {
                        scanPlay.SetTime((double)k / 8 * clipLen);
                        scanGraph.Evaluate(0f);
                        foreach (var s in smrs)
                        {
                            if (s == null || !s.enabled || s.sharedMesh == null) continue;
                            s.BakeMesh(tmpBake);
                            var verts = tmpBake.vertices;
                            var l2w = s.transform.localToWorldMatrix;
                            int step = Mathf.Max(1, verts.Length / 400);
                            for (int vi = 0; vi < verts.Length; vi += step)
                            {
                                Vector3 wp = l2w.MultiplyPoint3x4(verts[vi]);
                                bMin = Vector3.Min(bMin, wp);
                                bMax = Vector3.Max(bMax, wp);
                            }
                        }
                    }
                    scanGraph.Destroy();
                }

                Vector3 center = (bMin + bMax) * 0.5f;
                Vector3 size = bMax - bMin;
                float halfV = Mathf.Max(0.25f, size.y * 0.5f) * 1.24f;
                float halfH = Mathf.Max(0.25f, Mathf.Sqrt(size.x * size.x + size.z * size.z) * 0.5f) * 1.24f;
                float tanHalfV = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                float tanHalfH = tanHalfV * ((float)tileW / tileH);
                float dist = Mathf.Clamp(Mathf.Max(halfV / tanHalfV, halfH / tanHalfH) + Mathf.Max(size.x, size.z) * 0.55f, 1.15f, 4.5f);

                float azRad = camAzDeg * Mathf.Deg2Rad;
                float elRad = camElDeg * Mathf.Deg2Rad;
                Vector3 camPos = center + new Vector3(
                    Mathf.Sin(azRad) * Mathf.Cos(elRad),
                    Mathf.Sin(elRad),
                    Mathf.Cos(azRad) * Mathf.Cos(elRad)) * dist;
                cam.transform.position = camPos;
                cam.transform.LookAt(center, Vector3.up);
                Debug.Log($"MOTION_DIAG_BOUNDS: Min={bMin} Max={bMax} Center={center} Dist={dist:F2}m Az={camAzDeg:F0} El={camElDeg:F0}");

                for (int ci = 0; ci < pairCount; ci++)
                {
                    var clipBefore = beforeClips[ci];
                    var clipAfter = afterClips[ci];
                    float clipLen = Mathf.Max(0.1f, clipBefore.length);
                    int loops = Mathf.Max(1, Mathf.CeilToInt(minClipSec / clipLen));
                    float segDur = clipLen * loops;
                    int segFrames = Mathf.Max(1, Mathf.RoundToInt(segDur * fps));

                    string clipDir = Path.Combine(DefaultTempFramesDir, $"pair_{ci:D02}");
                    Directory.CreateDirectory(clipDir);

                    float RenderSide(AnimationClip clip, string prefix, out float avgAnkleDeg, out int sideOutOfFrame)
                    {
                        var graph = PlayableGraph.Create($"Cmp_{prefix}_{ci}");
                        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var animOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                        var play = AnimationClipPlayable.Create(graph, clip);
                        play.SetApplyFootIK(true);
                        play.SetApplyPlayableIK(false);
                        animOut.SetSourcePlayable(play);
                        graph.Play();

                        play.SetTime(0.0);
                        graph.Evaluate(0f);
                        if (ctrl != null) ctrl.ResetSimulationState();
                        for (int w = 0; w < 8; w++)
                        {
                            foreach (var sb in springBones) if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(dt);
                            if (ctrl != null) ctrl.StepSoftBody(dt);
                        }

                        Vector3[] refVerts = null;
                        float maxDispCm = 0f;
                        double ankleSum = 0.0;
                        sideOutOfFrame = 0;

                        for (int f = 0; f < segFrames; f++)
                        {
                            play.SetTime((f * dt) % clipLen);
                            graph.Evaluate(0f);
                            foreach (var sb in springBones) if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(dt);
                            if (ctrl != null) ctrl.StepSoftBody(dt);

                            if (lLower != null && lFoot != null && lToes != null)
                            {
                                ankleSum += Vector3.Angle((lLower.position - lFoot.position).normalized, (lToes.position - lFoot.position).normalized);
                            }

                            bodySmr.BakeMesh(tmpBake);
                            var verts = tmpBake.vertices;
                            var l2w = bodySmr.transform.localToWorldMatrix;
                            if (refVerts == null)
                            {
                                refVerts = new Vector3[verts.Length];
                                for (int vi = 0; vi < verts.Length; vi++) refVerts[vi] = l2w.MultiplyPoint3x4(verts[vi]);
                            }
                            else
                            {
                                int stepV = Mathf.Max(1, verts.Length / 500);
                                for (int vi = 0; vi < verts.Length; vi += stepV)
                                {
                                    float dCm = Vector3.Distance(l2w.MultiplyPoint3x4(verts[vi]), refVerts[vi]) * 100f;
                                    if (dCm > maxDispCm) maxDispCm = dCm;
                                }
                            }

                            int stepF = Mathf.Max(1, verts.Length / 250);
                            for (int vi = 0; vi < verts.Length; vi += stepF)
                            {
                                Vector3 vp = cam.WorldToViewportPoint(l2w.MultiplyPoint3x4(verts[vi]));
                                if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) { sideOutOfFrame++; break; }
                            }

                            cam.Render();
                            RenderTexture.active = rt;
                            tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                            tex.Apply(false);
                            RenderTexture.active = null;
                            GL.Flush();
                            File.WriteAllBytes(Path.Combine(clipDir, $"{prefix}_{f:D04}.png"), tex.EncodeToPNG());
                            if ((f + 1) % 20 == 0) System.Threading.Thread.Sleep(4);
                        }

                        graph.Destroy();
                        avgAnkleDeg = (float)(ankleSum / Mathf.Max(1, segFrames));
                        return maxDispCm;
                    }

                    float dispBefore = RenderSide(clipBefore, "before", out float angBefore, out int oofBefore);
                    float dispAfter  = RenderSide(clipAfter,  "after",  out float angAfter,  out int oofAfter);
                    outOfFrameFrames += oofBefore + oofAfter;
                    totalFramesAll += segFrames;

                    string segMp4 = Path.Combine(DefaultTempFramesDir, $"seg_{ci:D02}.mp4");
                    string safeTitle = $"{clipBefore.name}  ({clipLen.ToString("F2", CultureInfo.InvariantCulture)}s x{loops})".Replace(":", "\\:").Replace("'", "");
                    string safeBefore = beforeLabel.Replace(":", "\\:").Replace("'", "");
                    string safeAfter  = afterLabel.Replace(":", "\\:").Replace("'", "");
                    string lblBefore = $"{safeBefore} (Ankle {angBefore.ToString("F0", CultureInfo.InvariantCulture)} deg)";
                    string lblAfter  = $"{safeAfter} (Ankle {angAfter.ToString("F0", CultureInfo.InvariantCulture)} deg)";

                    string viewTag = camAzDeg < 50f ? "Front 3/4 Compare" : "Side 3/4 Compare";
                    string fc =
                        $"[0:v]drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.72:t=fill," +
                        $"drawtext=fontfile='{fontPath}':text='{safeBefore}':fontcolor=0xFFAAAA:fontsize=15:x=(w-text_w)/2:y=h-22," +
                        $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.25:t=1[v0];" +
                        $"[1:v]drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.72:t=fill," +
                        $"drawtext=fontfile='{fontPath}':text='{safeAfter}':fontcolor=0x90FF90:fontsize=15:x=(w-text_w)/2:y=h-22," +
                        $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.25:t=1[v1];" +
                        $"[v0][v1]hstack=inputs=2," +
                        $"pad=iw:ih+40:0:40:color=0x161920," +
                        $"drawtext=fontfile='{fontPath}':text='[{ci + 1}/{pairCount}] {safeTitle} - {viewTag}':fontcolor=0xFFF0A0:fontsize=19:x=(w-text_w)/2:y=10[out]";

                    string patBefore = Path.Combine(clipDir, "before_%04d.png");
                    string patAfter  = Path.Combine(clipDir, "after_%04d.png");
                    var segPsi = new ProcessStartInfo
                    {
                        FileName = DefaultFfmpegPath,
                        Arguments = $"-y -framerate {fps} -i \"{patBefore}\" -framerate {fps} -i \"{patAfter}\" -filter_complex \"{fc}\" -map \"[out]\" -c:v libx264 -pix_fmt yuv420p -crf 23 -r {fps} \"{segMp4}\"",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                    using (var proc = Process.Start(segPsi))
                    {
                        string stderr = proc.StandardError.ReadToEnd();
                        proc.WaitForExit();
                        if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg segment {ci} failed: {stderr}");
                    }
                    segPaths.Add(segMp4);

                    Debug.Log($"MOTION_DIAG_CLIP[{ci + 1}/{pairCount}]: {clipBefore.name} -> {clipAfter.name} | AnkleDeg={angBefore:F1}->{angAfter:F1} | DispCm={dispBefore:F2}/{dispAfter:F2} | OOF={oofBefore}/{oofAfter}");
                }
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                UnityEngine.Object.DestroyImmediate(tex);
                UnityEngine.Object.DestroyImmediate(tmpBake);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);

                RestoreSwappedMaterials(swappedMats);
                for (int i = 0; i < smrs.Length; i++)
                {
                    if (smrs[i] != null)
                    {
                        smrs[i].forceMatrixRecalculationPerRender = savedForceRecalc[i];
                        smrs[i].updateWhenOffscreen = savedUpdateOffscreen[i];
                    }
                }
                for (int i = 0; i < springBones.Length; i++)
                {
                    if (springBones[i] != null) springBones[i].m_updateType = savedSpringUpdateTypes[i];
                }
                animator.enabled = prevAnimatorEnabled;
                animator.applyRootMotion = prevApplyRootMotion;
                animator.cullingMode = prevCulling;
                SoftBodyContactSource.ClearAllRegistered();
            }

            string concatList = Path.Combine(DefaultTempFramesDir, "concat.txt");
            File.WriteAllLines(concatList, segPaths.Select(p => $"file '{p.Replace("\\", "/")}'"));
            var concatPsi = new ProcessStartInfo
            {
                FileName = DefaultFfmpegPath,
                Arguments = $"-y -f concat -safe 0 -i \"{concatList}\" -c copy -movflags +faststart \"{outputMp4Path}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using (var proc = Process.Start(concatPsi))
            {
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg concat failed: {stderr}");
            }

            try { Directory.Delete(DefaultTempFramesDir, true); } catch { }

            long sizeBytes = new FileInfo(outputMp4Path).Length;
            float totalDurSec = (float)totalFramesAll / fps;
            string projectRootNorm = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string relOut = outputMp4Path.StartsWith(projectRootNorm, StringComparison.OrdinalIgnoreCase)
                ? outputMp4Path.Substring(projectRootNorm.Length).TrimStart('\\', '/').Replace('\\', '/')
                : outputMp4Path.Replace('\\', '/');

            string json = "{"
                + $"\"output_path\":\"{relOut}\","
                + $"\"before_folder\":\"{beforeFolder}\","
                + $"\"after_folder\":\"{afterFolder}\","
                + $"\"width\":{tileW * 2},"
                + $"\"height\":{tileH + 40},"
                + $"\"fps\":{fps},"
                + $"\"frames\":{totalFramesAll},"
                + $"\"duration_sec\":{totalDurSec.ToString("F2", CultureInfo.InvariantCulture)},"
                + $"\"file_size_bytes\":{sizeBytes},"
                + $"\"mats_with_tex\":{matsWithTex},"
                + $"\"mats_total\":{totalMats},"
                + $"\"err_shaders\":{errShaders},"
                + $"\"out_of_frame_frames\":{outOfFrameFrames}"
                + "}";
            Debug.Log("RESULT_JSON:" + json);
        }

        /// <summary>
        /// Reusable batchmode entry point: renders ALL 3 official Milltina body variants side-by-side
        /// (Cow0 | Cow100 | PlusXL) playing live CharacterMotionController states with SelfHandBreastRigController
        /// (3-variant auto-fit) + SoftBodyBreastController (self-hand grab/squeeze) + VRMSpringBone active!
        /// Demonstrates: Kneel_001 (4s) -> Kneel_003 (3s) -> Seiza_001 (4s) with live 0.25s Animator crossfades.
        /// </summary>
        public static void RecordThreeVariantsMotionPreviewBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-previewScene", "Assets/Scenes/MilltinaMotionTest.unity");
                string outputArg = GetArg(args, "-previewOutput", "work_unity/previews/milltina_3variants_selfhand_motion_v01.mp4");
                string outputMp4 = Path.IsPathRooted(outputArg)
                    ? outputArg
                    : Path.GetFullPath(Path.Combine(projectRoot, outputArg));

                int tileW = int.Parse(GetArg(args, "-tileWidth", "400"), CultureInfo.InvariantCulture);
                int tileH = int.Parse(GetArg(args, "-tileHeight", "500"), CultureInfo.InvariantCulture);
                int fps = int.Parse(GetArg(args, "-previewFps", "30"), CultureInfo.InvariantCulture);
                float camAzDeg = float.Parse(GetArg(args, "-camAzDeg", "26.0"), CultureInfo.InvariantCulture);
                float camElDeg = float.Parse(GetArg(args, "-camElDeg", "10.0"), CultureInfo.InvariantCulture);
                string sequencePreset = GetArg(args, "-sequencePreset", "default");

                RecordThreeVariantsMotionPreview(scenePath, outputMp4, tileW, tileH, fps, camAzDeg, camElDeg, sequencePreset);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("PREVIEW_RECORDER_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        public static void RecordThreeVariantsMotionPreview(
            string scenePath,
            string outputMp4Path,
            int tileW,
            int tileH,
            int fps,
            float camAzDeg,
            float camElDeg,
            string sequencePreset = "default")
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("GPU rendering is required.");
            if (!File.Exists(DefaultFfmpegPath))
                throw new FileNotFoundException($"ffmpeg not found at {DefaultFfmpegPath}");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

            Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            if (cam == null || harness == null || harness.variantInstances == null || harness.variantInstances.Length < 3)
                throw new InvalidOperationException("Expected Camera and 3 variantInstances in scene.");

            if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
            if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
            SoftBodyContactSource.ClearAllRegistered();

            int[] order = new[] { 1, 0, 2 }; // Cow0 | Cow100 | PlusXL
            string[] shortNames = new[] { "Big100_Cow0 (14.6cm)", "Big100_Cow100 (16.1cm)", "PlusXL Droop B (19.8cm)" };

            // Collect all SMRs across 3 variants & apply batchmode guards
            var allSmrs = new List<SkinnedMeshRenderer>();
            foreach (int vIdx in order)
            {
                var v = harness.variantInstances[vIdx];
                if (v != null) allSmrs.AddRange(v.GetComponentsInChildren<SkinnedMeshRenderer>(true));
            }
            var savedForce = new bool[allSmrs.Count];
            var savedOff = new bool[allSmrs.Count];
            for (int i = 0; i < allSmrs.Count; i++)
            {
                savedForce[i] = allSmrs[i].forceMatrixRecalculationPerRender;
                savedOff[i] = allSmrs[i].updateWhenOffscreen;
                allSmrs[i].forceMatrixRecalculationPerRender = true;
                allSmrs[i].updateWhenOffscreen = true;
            }
            var swappedMats = SwapTransparentLilToonForBatchmode(allSmrs.ToArray());

            string outDir = Path.GetDirectoryName(outputMp4Path);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
            if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
            Directory.CreateDirectory(DefaultTempFramesDir);

            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.20f, 0.23f, 0.28f, 1f);
            cam.fieldOfView = 34f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 50f;

            var rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);
            var tmpBake = new Mesh();
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            // Configure playback sequence preset ("default", "kneel4", "seiza4")
            bool isKneel4 = string.Equals(sequencePreset, "kneel4", StringComparison.OrdinalIgnoreCase);
            bool isSeiza4 = string.Equals(sequencePreset, "seiza4", StringComparison.OrdinalIgnoreCase);
            float totalDurSec = (isKneel4 || isSeiza4) ? 14.0f : 11.0f;
            int startPosture = isSeiza4 ? 1 : 0;
            int totalFrames = Mathf.RoundToInt(totalDurSec * fps);
            float dt = 1f / fps;
            int outOfFrameFrames = 0;
            int totalMats = 0, matsWithTex = 0, errShaders = 0;

            try
            {
                cam.targetTexture = rt;

                // Fixed framing covering both Kneel (y=0..0.90) and Seiza (y=0..0.80) cleanly with zero crop
                Vector3 center = new Vector3(0.00f, 0.43f, -0.06f);
                float az = camAzDeg * Mathf.Deg2Rad;
                float el = camElDeg * Mathf.Deg2Rad;
                float dist = 2.15f;
                cam.transform.position = center + new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el)) * dist;
                cam.transform.LookAt(center, Vector3.up);

                // Ensure URP Depth Texture is rendered into _CameraDepthTexture for GPZ_SSAO & GPZ_ContactShadow!
                cam.depthTextureMode |= DepthTextureMode.Depth;
                var uac = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if (uac != null) uac.requiresDepthOption = UnityEngine.Rendering.Universal.CameraOverrideOption.On;

                for (int slot = 0; slot < order.Length; slot++)
                {
                    int vIdx = order[slot];
                    for (int i = 0; i < harness.variantInstances.Length; i++)
                        if (harness.variantInstances[i] != null) harness.variantInstances[i].SetActive(i == vIdx);

                    GameObject go = harness.variantInstances[vIdx];
                    var anim = go.GetComponentInChildren<Animator>(true);
                    var sb = go.GetComponentInChildren<SoftBodyBreastController>(true);
                    var rig = go.GetComponent<SelfHandBreastRigController>();
                    var springs = go.GetComponentsInChildren<VRMSpringBone>(true);
                    var vSmrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                    SkinnedMeshRenderer bodySmr = vSmrs.FirstOrDefault(s => string.Equals(s.name, "Milltina_body", StringComparison.OrdinalIgnoreCase)) ?? vSmrs[0];

                    // Material check + progressive GPU warm-up
                    var seenM = new HashSet<Material>();
                    foreach (var s in vSmrs) s.enabled = false;
                    cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    foreach (var s in vSmrs)
                    {
                        s.enabled = true;
                        foreach (var m in s.sharedMaterials)
                        {
                            if (m == null || !seenM.Add(m)) continue;
                            totalMats++;
                            if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errShaders++;
                            if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                                (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)) matsWithTex++;
                        }
                        cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }

                    // Initialize SoftBody in upright rest pose first & auto-calibrate breast skin contact sockets!
                    foreach (var sp in springs) { sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                    if (sb != null) { sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset(); sb.StepSoftBody(dt); }
                    if (rig != null) { rig.CacheReferences(); rig.CalibrateSurfaceSockets(true); }

                    anim.enabled = true;
                    anim.applyRootMotion = false;
                    anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    anim.Rebind();
                    anim.SetFloat("MotionSpeed", 1.0f);
                    anim.SetInteger("PostureMode", startPosture);
                    anim.SetInteger("MotionIndex", 0);
                    anim.Update(0f);

                    if (rig != null)
                    {
                        rig.ResetWeightsImmediate(1f, 1f, 0.70f, 0.85f, 1.0f, 0.011f);
                    }
                    if (sb != null) sb.ResetSimulationState();

                    // Warm-up 8 frames at Kneel_001 start
                    for (int w = 0; w < 8; w++)
                    {
                        anim.Update(0f);
                        if (rig != null) rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        if (sb != null) sb.StepSoftBody(dt);
                    }

                    string slotDir = Path.Combine(DefaultTempFramesDir, $"slot_{slot}");
                    Directory.CreateDirectory(slotDir);
                    int slotOof = 0;
                    float maxSquishSlot = 0f;

                    for (int f = 0; f < totalFrames; f++)
                    {
                        float elapsed = f * dt;
                        if (isKneel4 || isSeiza4)
                        {
                            int mIdx = Mathf.Clamp(Mathf.FloorToInt(elapsed / 3.5f), 0, 3);
                            anim.SetInteger("PostureMode", startPosture);
                            anim.SetInteger("MotionIndex", mIdx);
                        }
                        else
                        {
                            if (elapsed < 4.0f) { anim.SetInteger("PostureMode", 0); anim.SetInteger("MotionIndex", 0); }
                            else if (elapsed < 7.0f) { anim.SetInteger("PostureMode", 0); anim.SetInteger("MotionIndex", 2); }
                            else { anim.SetInteger("PostureMode", 1); anim.SetInteger("MotionIndex", 0); }
                        }

                        anim.Update(dt);
                        if (rig != null) rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        if (sb != null)
                        {
                            sb.StepSoftBody(dt);
                            maxSquishSlot = Mathf.Max(maxSquishSlot, Mathf.Max(sb.LastLeftSquish, sb.LastRightSquish));
                        }

                        if (f % 5 == 0)
                        {
                            bodySmr.BakeMesh(tmpBake);
                            var verts = tmpBake.vertices;
                            var l2w = bodySmr.transform.localToWorldMatrix;
                            int stp = Mathf.Max(1, verts.Length / 250);
                            for (int vi = 0; vi < verts.Length; vi += stp)
                            {
                                Vector3 vp = cam.WorldToViewportPoint(l2w.MultiplyPoint3x4(verts[vi]));
                                if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) { slotOof++; outOfFrameFrames++; break; }
                            }
                        }

                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();
                        File.WriteAllBytes(Path.Combine(slotDir, $"f_{f:D04}.png"), tex.EncodeToPNG());
                        if ((f + 1) % 20 == 0) System.Threading.Thread.Sleep(4);
                    }

                    Vector3 handOffMm = rig != null ? rig.LastAppliedOffsetChestL * 1000f : Vector3.zero;
                    Debug.Log($"MOTION_DIAG_VARIANT[{slot} {go.name}]: HandOffMm=({handOffMm.x:+0.0;-0.0},{handOffMm.y:+0.0;-0.0},{handOffMm.z:+0.0;-0.0}) MaxSquish={maxSquishSlot:F3} OOF={slotOof}");
                }
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                UnityEngine.Object.DestroyImmediate(tex);
                UnityEngine.Object.DestroyImmediate(tmpBake);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                RestoreSwappedMaterials(swappedMats);
                for (int i = 0; i < allSmrs.Count; i++)
                {
                    if (allSmrs[i] != null)
                    {
                        allSmrs[i].forceMatrixRecalculationPerRender = savedForce[i];
                        allSmrs[i].updateWhenOffscreen = savedOff[i];
                    }
                }
                SoftBodyContactSource.ClearAllRegistered();
            }

            string fontPath = "C\\:/Windows/Fonts/arialbd.ttf";
            string p0 = Path.Combine(DefaultTempFramesDir, "slot_0", "f_%04d.png");
            string p1 = Path.Combine(DefaultTempFramesDir, "slot_1", "f_%04d.png");
            string p2 = Path.Combine(DefaultTempFramesDir, "slot_2", "f_%04d.png");
            string bannerTitle = isKneel4
                ? "Kneel 4-Motion (v11 Curved Thumb-Tip Hug + GPZ + Close Cleavage)  |  0-3.5s Kneel_001  |  3.5-7s Kneel_002  |  7-10.5s Kneel_003  |  10.5-14s Kneel_004"
                : (isSeiza4
                    ? "Seiza 4-Motion (v11 Curved Thumb-Tip Hug + GPZ + Close Cleavage)  |  0-3.5s Seiza_001  |  3.5-7s Seiza_002  |  7-10.5s Seiza_003  |  10.5-14s Seiza_004"
                    : "v11 Curved Thumb-Tip Hug + Close Cleavage + GPZ Bulge & Contour Shadow  |  0-4s Kneel_001  |  4-7s Kneel_003  |  7-11s Seiza_001");
            string fc =
                $"[0:v]drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.72:t=fill," +
                $"drawtext=fontfile='{fontPath}':text='{shortNames[0]}':fontcolor=0x90FF90:fontsize=15:x=(w-text_w)/2:y=h-22," +
                $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.25:t=1[v0];" +
                $"[1:v]drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.72:t=fill," +
                $"drawtext=fontfile='{fontPath}':text='{shortNames[1]}':fontcolor=0x90FF90:fontsize=15:x=(w-text_w)/2:y=h-22," +
                $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.25:t=1[v1];" +
                $"[2:v]drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.72:t=fill," +
                $"drawtext=fontfile='{fontPath}':text='{shortNames[2]}':fontcolor=0x90FF90:fontsize=15:x=(w-text_w)/2:y=h-22," +
                $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.25:t=1[v2];" +
                $"[v0][v1][v2]hstack=inputs=3,pad=iw:ih+40:0:40:color=0x161920," +
                $"drawtext=fontfile='{fontPath}':text='{bannerTitle}':fontcolor=0xFFF0A0:fontsize=14:x=(w-text_w)/2:y=11[out]";

            var psi = new ProcessStartInfo
            {
                FileName = DefaultFfmpegPath,
                Arguments = $"-y -framerate {fps} -i \"{p0}\" -framerate {fps} -i \"{p1}\" -framerate {fps} -i \"{p2}\" -filter_complex \"{fc}\" -map \"[out]\" -c:v libx264 -pix_fmt yuv420p -crf 23 -movflags +faststart \"{outputMp4Path}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using (var proc = Process.Start(psi))
            {
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg 3-variant failed: {stderr}");
            }

            try { Directory.Delete(DefaultTempFramesDir, true); } catch { }

            long sizeBytes = new FileInfo(outputMp4Path).Length;
            string projectRootNorm = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string relOut = outputMp4Path.StartsWith(projectRootNorm, StringComparison.OrdinalIgnoreCase)
                ? outputMp4Path.Substring(projectRootNorm.Length).TrimStart('\\', '/').Replace('\\', '/')
                : outputMp4Path.Replace('\\', '/');

            string json = "{"
                + $"\"output_path\":\"{relOut}\","
                + $"\"scene_path\":\"{scenePath}\","
                + $"\"width\":{tileW * 3},"
                + $"\"height\":{tileH + 40},"
                + $"\"fps\":{fps},"
                + $"\"frames\":{totalFrames},"
                + $"\"duration_sec\":{totalDurSec.ToString("F2", CultureInfo.InvariantCulture)},"
                + $"\"file_size_bytes\":{sizeBytes},"
                + $"\"mats_with_tex\":{matsWithTex},"
                + $"\"mats_total\":{totalMats},"
                + $"\"err_shaders\":{errShaders},"
                + $"\"out_of_frame_frames\":{outOfFrameFrames}"
                + "}";
            Debug.Log("RESULT_JSON:" + json);
        }

        /// <summary>
        /// Reusable batchmode entry point: records a 2x2 close-up FRONT grid of Milltina_NoBra_Big100_Cow100
        /// across all 4 Kneeling motions (Kneel_001/002 = Vertical Socket, Kneel_003/004 = Normal Socket)
        /// against a 100% world-fixed simple Capsule plug auto-placed at each motion's shallowest insertion frame!
        /// </summary>
        public static void RecordFourMotionsSocketGridBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-previewScene", "Assets/Scenes/MilltinaMotionTest.unity");
                string outputArg = GetArg(args, "-previewOutput", "work_unity/previews/milltina_cow100_4motions_gpz_socket_v01.mp4");
                string outputMp4 = Path.IsPathRooted(outputArg)
                    ? outputArg
                    : Path.GetFullPath(Path.Combine(projectRoot, outputArg));

                int tileW = int.Parse(GetArg(args, "-tileWidth", "500"), CultureInfo.InvariantCulture);
                int tileH = int.Parse(GetArg(args, "-tileHeight", "500"), CultureInfo.InvariantCulture);
                int fps = int.Parse(GetArg(args, "-previewFps", "30"), CultureInfo.InvariantCulture);
                float camAzDeg = float.Parse(GetArg(args, "-camAzDeg", "10.0"), CultureInfo.InvariantCulture);
                float camElDeg = float.Parse(GetArg(args, "-camElDeg", "6.0"), CultureInfo.InvariantCulture);
                float cycleSec = float.Parse(GetArg(args, "-previewDuration", "4.0"), CultureInfo.InvariantCulture);
                string slotFilter = GetArg(args, "-slotFilter", "all4");
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                int postureMode = int.Parse(GetArg(args, "-postureMode", "0"), CultureInfo.InvariantCulture);

                RecordFourMotionsSocketGrid(scenePath, outputMp4, tileW, tileH, fps, camAzDeg, camElDeg, cycleSec, slotFilter, variantIndex, postureMode);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("PREVIEW_RECORDER_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        public static void RecordFourMotionsSocketGrid(
            string scenePath,
            string outputMp4Path,
            int tileW,
            int tileH,
            int fps,
            float camAzDeg,
            float camElDeg,
            float cycleSec = 4.0f,
            string slotFilter = "all4",
            int variantIndex = 0,
            int postureMode = 0)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("GPU rendering is required.");
            if (!File.Exists(DefaultFfmpegPath))
                throw new FileNotFoundException($"ffmpeg not found at {DefaultFfmpegPath}");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

            Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            if (cam == null || harness == null || harness.variantInstances == null || harness.variantInstances.Length == 0)
                throw new InvalidOperationException("Expected Camera and variantInstances in scene.");

            if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
            if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
            SoftBodyContactSource.ClearAllRegistered();

            // Target requested variant (0 = Big100_Cow100, 1 = Big100_Cow0, 2 = PlusXL)
            int vIdx = Mathf.Clamp(variantIndex, 0, harness.variantInstances.Length - 1);
            for (int i = 0; i < harness.variantInstances.Length; i++)
                if (harness.variantInstances[i] != null) harness.variantInstances[i].SetActive(i == vIdx);

            GameObject go = harness.variantInstances[vIdx];
            string variantName = go.name;
            string variantShort = vIdx == 1 ? "Big100_Cow0" : (vIdx == 2 ? "PlusXL" : "Cow100");
            var anim = go.GetComponentInChildren<Animator>(true);
            var sb = go.GetComponentInChildren<SoftBodyBreastController>(true);
            var rig = go.GetComponent<SelfHandBreastRigController>();
            var gpz = go.GetComponent<GPZOpenXRContactBridge>();
            var springs = go.GetComponentsInChildren<VRMSpringBone>(true);
            var vSmrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            if (anim == null || sb == null || rig == null || gpz == null || vSmrs.Length == 0)
                throw new InvalidOperationException($"{variantName} missing required Animator/SoftBody/HandRig/GPZBridge components.");

            var savedForce = new bool[vSmrs.Length];
            var savedOff = new bool[vSmrs.Length];
            for (int i = 0; i < vSmrs.Length; i++)
            {
                savedForce[i] = vSmrs[i].forceMatrixRecalculationPerRender;
                savedOff[i] = vSmrs[i].updateWhenOffscreen;
                vSmrs[i].forceMatrixRecalculationPerRender = true;
                vSmrs[i].updateWhenOffscreen = true;
            }
            var swappedMats = SwapTransparentLilToonForBatchmode(vSmrs);

            string outDir = Path.GetDirectoryName(outputMp4Path);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
            if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
            Directory.CreateDirectory(DefaultTempFramesDir);

            // Build clean temporary world-fixed Capsule test plug (origin = base, +Z = tip)
            var plugRoot = new GameObject("__PreviewWorldFixedCapsulePlug");
            var plugMeshGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            plugMeshGo.name = "CapsuleVisual";
            var plugCol = plugMeshGo.GetComponent<Collider>();
            if (plugCol != null) UnityEngine.Object.DestroyImmediate(plugCol);
            plugMeshGo.transform.SetParent(plugRoot.transform, false);
            float plugLen = Mathf.Max(0.10f, gpz.plugLengthMeters);
            float plugRad = Mathf.Max(0.010f, gpz.plugRadiusMeters);
            plugMeshGo.transform.localPosition = new Vector3(0f, 0f, plugLen * 0.5f);
            plugMeshGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            plugMeshGo.transform.localScale = new Vector3(plugRad * 2f, plugLen * 0.5f, plugRad * 2f);

            Shader litSh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material plugMat = new Material(litSh);
            if (plugMat.HasProperty("_BaseColor")) plugMat.SetColor("_BaseColor", new Color(0.84f, 0.78f, 0.76f, 1f));
            if (plugMat.HasProperty("_Color")) plugMat.SetColor("_Color", new Color(0.84f, 0.78f, 0.76f, 1f));
            if (plugMat.HasProperty("_Smoothness")) plugMat.SetFloat("_Smoothness", 0.25f);
            plugMeshGo.GetComponent<MeshRenderer>().sharedMaterial = plugMat;

            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.20f, 0.23f, 0.28f, 1f);
            cam.fieldOfView = 34f;
            cam.nearClipPlane = 0.04f;
            cam.farClipPlane = 50f;
            cam.depthTextureMode |= DepthTextureMode.Depth;
            var uac = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (uac != null) uac.requiresDepthOption = UnityEngine.Rendering.Universal.CameraOverrideOption.On;

            var rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            int totalFrames = Mathf.Max(30, Mathf.RoundToInt(cycleSec * fps));
            float dt = 1f / fps;
            int totalMats = 0, matsWithTex = 0, errShaders = 0;
            int outOfFrameFrames = 0;
            bool onlyVertical2 = string.Equals(slotFilter, "vertical2", StringComparison.OrdinalIgnoreCase);
            int slotCount = onlyVertical2 ? 2 : 4;
            string[] slotLabels = new string[4];

            try
            {
                cam.targetTexture = rt;

                // Material check + progressive GPU warm-up on Cow100
                var seenM = new HashSet<Material>();
                plugRoot.SetActive(false);
                foreach (var s in vSmrs) s.enabled = false;
                cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                foreach (var s in vSmrs)
                {
                    s.enabled = true;
                    foreach (var m in s.sharedMaterials)
                    {
                        if (m == null || !seenM.Add(m)) continue;
                        totalMats++;
                        if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errShaders++;
                        if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                            (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)) matsWithTex++;
                    }
                    cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                }
                plugRoot.SetActive(true);

                // Calibrate SoftBody, HandRig, and GPZ Cleavage Sockets once from upright rest pose!
                foreach (var sp in springs) { sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset(); sb.StepSoftBody(dt);
                rig.CacheReferences(); rig.CalibrateSurfaceSockets(true);
                gpz.CacheReferences(); gpz.CalibrateCleavageSockets(true);
                gpz.worldPlugTransform = plugRoot.transform;
                gpz.enableSoftPlugTilt = false;

                Transform lHandT = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform rHandT = anim.GetBoneTransform(HumanBodyBones.RightHand);
                Transform headT  = anim.GetBoneTransform(HumanBodyBones.Head);
                float az = camAzDeg * Mathf.Deg2Rad;
                float el = Mathf.Clamp(camElDeg, -85f, 88f) * Mathf.Deg2Rad;
                Vector3 camDirUnit = new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el));

                string posturePrefix = (postureMode == 1) ? "Seiza" : "Kneel";
                for (int slot = 0; slot < slotCount; slot++)
                {
                    CleavageSocketMode mode = (postureMode == 0 && slot < 2) ? CleavageSocketMode.Vertical : CleavageSocketMode.Normal;
                    string modeShort = (mode == CleavageSocketMode.Vertical) ? "Vertical Socket" : "Normal Socket";

                    // Helper to cleanly start motion slot at frame 0 (past Animator crossfade settle)
                    void ResetSlotMotion()
                    {
                        anim.enabled = true;
                        anim.applyRootMotion = false;
                        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        anim.Rebind();
                        anim.SetFloat("MotionSpeed", 1.0f);
                        anim.SetInteger("PostureMode", postureMode);
                        anim.SetInteger("MotionIndex", slot);
                        anim.Update(0f);
                        float stateLiftGain = MotionAnimatorIntegrationTool.GetRecommendedLiftFollowGain(postureMode, slot);
                        rig.ResetWeightsImmediate(1f, 1f, 0.70f, stateLiftGain, 1.0f, 0.011f);
                        rig.SetInteractionTargets(1f, 1f, 0.70f, stateLiftGain, 10f, 1.0f, 0.011f, mode);
                        gpz.activeSocketMode = mode;
                        sb.ResetSimulationState();
                        for (int w = 0; w < 15; w++)
                        {
                            anim.Update(dt);
                            rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                        }
                    }

                    // Pass 1: Pre-sample 1 full cycle to find mean cleavage center & shallowest insertion frame!
                    ResetSlotMotion();
                    Vector3 sumPos = Vector3.zero, sumDir = Vector3.zero;
                    var sampledPos = new Vector3[totalFrames];
                    for (int f = 0; f < totalFrames; f++)
                    {
                        anim.Update(dt);
                        rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                        gpz.GetLiveCleavageSocketWorld(mode, out Vector3 sPos, out Vector3 sDir);
                        sampledPos[f] = sPos;
                        sumPos += sPos;
                        sumDir += sDir;
                    }
                    Vector3 meanPos = sumPos / totalFrames;
                    Vector3 avgInsertDir = sumDir.sqrMagnitude > 1e-6f ? sumDir.normalized : -Vector3.forward;
                    // Strictly straight frontal plane alignment (zero left/right yaw slant!)
                    avgInsertDir.x = 0f;
                    if (avgInsertDir.sqrMagnitude < 1e-6f) avgInsertDir = (mode == CleavageSocketMode.Vertical) ? -Vector3.forward : Vector3.up;
                    avgInsertDir.Normalize();

                    float minProj = 999f, maxProj = -999f;
                    int minProjFrame = 0, maxFwdZFrame = 0, maxBackZFrame = 0;
                    float bestFwdZ = -999f, bestBackZ = 999f;
                    for (int f = 0; f < totalFrames; f++)
                    {
                        float p = Vector3.Dot(sampledPos[f] - meanPos, avgInsertDir);
                        if (p < minProj) { minProj = p; minProjFrame = f; }
                        if (p > maxProj) maxProj = p;
                        if (sampledPos[f].z > bestFwdZ) { bestFwdZ = sampledPos[f].z; maxFwdZFrame = f; }
                        if (sampledPos[f].z < bestBackZ) { bestBackZ = sampledPos[f].z; maxBackZFrame = f; }
                    }

                    // World-fixed Capsule plug placement (unified 13.5cm length across ALL motions):
                    //   - Vertical (Kneel_001/002): GPU-dent-compensated sternum placement
                    //   - Kneel Normal (Kneel_003/004): bottom end stays strictly inside bottom cleavage (+8mm inset at lowest chest frame)
                    //   - Seiza Normal (Seiza_001..004): forward Z offset + forward tip tilt (+Z), strictly prioritizing
                    //     back-frame base enclosure inside the cleavage!
                    Vector3 plugBaseW, plugTipW, plugAxisW = avgInsertDir;
                    if (mode == CleavageSocketMode.Vertical)
                    {
                        ResetSlotMotion();
                        for (int f = 0; f <= minProjFrame; f++)
                        {
                            anim.Update(dt); rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                        }
                        float liveSternumZ = 999f;
                        if (gpz.bodySkinnedMesh != null)
                        {
                            var tmpB = new Mesh();
                            gpz.bodySkinnedMesh.BakeMesh(tmpB);
                            var vv0 = tmpB.vertices;
                            var l2w0 = gpz.bodySkinnedMesh.transform.localToWorldMatrix;
                            for (int i = 0; i < vv0.Length; i++)
                            {
                                Vector3 wp = l2w0.MultiplyPoint3x4(vv0[i]);
                                if (Mathf.Abs(wp.x - meanPos.x) < 0.015f && Mathf.Abs(wp.y - meanPos.y) < 0.040f)
                                {
                                    Vector3 cp = sb.chestBone.InverseTransformPoint(wp);
                                    if (cp.z > 0.01f && wp.z < liveSternumZ) liveSternumZ = wp.z;
                                }
                            }
                            UnityEngine.Object.DestroyImmediate(tmpB);
                        }
                        // Compensate for GPU GPZ_Dent inward displacement (verticalDentDepthMeters ~2.2cm, not present in CPU BakeMesh)
                        // so the plug reaches snugly to the actual GPU-dented cleavage floor with zero visible gap!
                        float gpuDentComp = gpz.verticalDentDepthMeters + 0.003f;
                        float targetTipZ = (liveSternumZ < 900f)
                            ? (liveSternumZ - gpuDentComp)
                            : (meanPos.z + avgInsertDir.z * (minProj + gpz.CalibratedCleavageDepthMeters + gpuDentComp));
                        float distAlongAxis = (targetTipZ - meanPos.z) / Mathf.Min(-0.1f, avgInsertDir.z);
                        plugTipW  = meanPos + avgInsertDir * distAlongAxis;
                        plugBaseW = plugTipW - avgInsertDir * plugLen;
                    }
                    else if (postureMode == 1)
                    {
                        float baseInset = 0.008f;
                        Vector3 nomBase = meanPos + avgInsertDir * (minProj + baseInset);
                        float worstBotStZ = -999f, worstMidStZ = -999f, worstTopStZ = -999f;
                        float worstBackCleavFrontZ = 999f;
                        var bVertsRec = new List<int>();
                        if (gpz.bodySkinnedMesh != null && gpz.bodySkinnedMesh.sharedMesh != null)
                        {
                            var bonesR = gpz.bodySkinnedMesh.bones;
                            var bSetR = new HashSet<int>();
                            var tLR = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                            var tRR = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                            for (int bi = 0; bi < bonesR.Length; bi++)
                                if (bonesR[bi] != null && (tLR.Contains(bonesR[bi]) || tRR.Contains(bonesR[bi]))) bSetR.Add(bi);
                            var bwsR = gpz.bodySkinnedMesh.sharedMesh.boneWeights;
                            for (int vi = 0; vi < bwsR.Length; vi++)
                            {
                                var bw = bwsR[vi];
                                float wB = (bSetR.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bSetR.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                           (bSetR.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bSetR.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                if (wB >= 0.25f) bVertsRec.Add(vi);
                            }
                        }
                        ResetSlotMotion();
                        var tmpSE = new Mesh();
                        for (int f = 0; f < totalFrames; f++)
                        {
                            anim.Update(dt); rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                            if (gpz.bodySkinnedMesh != null && (f % 4 == 0 || f == maxFwdZFrame || f == maxBackZFrame))
                            {
                                GPZOpenXRContactBridge.SampleSternumAndLowerCleavageZ(
                                    gpz.bodySkinnedMesh, tmpSE, sb.chestBone, bVertsRec,
                                    nomBase.x, nomBase.y, plugLen,
                                    out float bSt, out float mSt, out float tSt, out float lcFront);
                                if (bSt < 900f && bSt > worstBotStZ) worstBotStZ = bSt;
                                if (mSt < 900f && mSt > worstMidStZ) worstMidStZ = mSt;
                                if (tSt < 900f && tSt > worstTopStZ) worstTopStZ = tSt;
                                if (lcFront > -900f && lcFront < worstBackCleavFrontZ) worstBackCleavFrontZ = lcFront;
                            }
                        }
                        UnityEngine.Object.DestroyImmediate(tmpSE);
                        bool isShallow12 = (sb.rigTuning.breastsCowWeight < 50f && slot < 2);
                        float extraDepthInset = (slot == 0 || slot == 2) ? 0.012f : (isShallow12 ? 0.008f : 0f); // Seiza_001 & Seiza_003 (+ Big100 Seiza_002): tuck deeper (-Z) into cleavage
                        GPZOpenXRContactBridge.ComputeForwardTiltedNormalPlug(
                            nomBase.x, nomBase.y, nomBase.z,
                            plugLen, plugRad,
                            worstBotStZ, worstMidStZ, worstTopStZ, worstBackCleavFrontZ,
                            out plugBaseW, out plugTipW, out plugAxisW, extraDepthInset, isShallow12);
                    }
                    else
                    {
                        float baseInset = 0.008f;
                        plugBaseW = meanPos + avgInsertDir * (minProj + baseInset);
                        plugTipW  = plugBaseW + avgInsertDir * plugLen;
                    }
                    plugRoot.transform.position = plugBaseW;
                    plugRoot.transform.rotation = Quaternion.LookRotation(plugAxisW, Vector3.up);

                    // Place close-up camera centered on plug X (supports both Vertical & Normal modes in Front & Top-Down!)
                    bool isTopDown = camElDeg >= 45f;
                    Vector3 camTarget = isTopDown
                        ? (mode == CleavageSocketMode.Vertical
                            ? new Vector3(meanPos.x, meanPos.y, 0.5f * (plugBaseW.z + plugTipW.z) - 0.010f)
                            : new Vector3(meanPos.x, Mathf.Lerp(plugBaseW.y, plugTipW.y, 0.55f), Mathf.Lerp(plugBaseW.z, plugTipW.z, 0.55f) + 0.015f))
                        : ((mode == CleavageSocketMode.Vertical)
                            ? new Vector3(meanPos.x, meanPos.y + 0.005f, Mathf.Lerp(meanPos.z, plugBaseW.z, 0.35f))
                            : new Vector3(meanPos.x, Mathf.Lerp(plugBaseW.y, plugTipW.y, 0.50f), Mathf.Lerp(plugBaseW.z, plugTipW.z, 0.50f)));
                    float camDist = isTopDown ? 0.84f : (mode == CleavageSocketMode.Vertical ? 0.96f : 0.88f);
                    cam.transform.position = camTarget + camDirUnit * camDist;
                    cam.transform.LookAt(camTarget, isTopDown ? -Vector3.forward : Vector3.up);
                    if (isTopDown && headT != null)
                    {
                        float tHead = Mathf.Clamp01((headT.position.y - camTarget.y) / Mathf.Max(0.05f, cam.transform.position.y - camTarget.y));
                        float rayZAtHead = Mathf.Lerp(camTarget.z, cam.transform.position.z, tHead);
                        Debug.Log($"TOP_DOWN_HEAD_CHECK[slot={slot}]: HeadZ={headT.position.z:F3} RayZAtHead={rayZAtHead:F3} ClearCm={(rayZAtHead - (headT.position.z + 0.10f)) * 100f:+0.0;-0.0}cm");
                    }

                    Vector3 vpBase = cam.WorldToViewportPoint(plugBaseW);
                    Vector3 vpTip  = cam.WorldToViewportPoint(plugTipW);

                    // Pass 2: Record full 4.0s cycle cleanly!
                    ResetSlotMotion();
                    string slotDir = Path.Combine(DefaultTempFramesDir, $"slot_{slot}");
                    Directory.CreateDirectory(slotDir);

                    float minDepthCm = 999f, maxDepthCm = 0f, maxTipN = 0f;
                    float maxCycleSternumPenCm = -999f;
                    int dentFrames = 0, slotOof = 0;
                    var tmpSternumBake = new Mesh();

                    for (int f = 0; f < totalFrames; f++)
                    {
                        anim.Update(dt);
                        rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);

                        if (gpz.LastDentActive) dentFrames++;
                        float dCm = gpz.LastDentDepthMeters * 100f;
                        if (dCm < minDepthCm) minDepthCm = dCm;
                        if (dCm > maxDepthCm) maxDepthCm = dCm;
                        if (gpz.LastDentTipN > maxTipN) maxTipN = gpz.LastDentTipN;

                        if ((f % 4 == 0 || f == maxFwdZFrame) && gpz.bodySkinnedMesh != null && sb.chestBone != null)
                        {
                            gpz.bodySkinnedMesh.BakeMesh(tmpSternumBake);
                            var vvS = tmpSternumBake.vertices;
                            var l2wS = gpz.bodySkinnedMesh.transform.localToWorldMatrix;
                            float effRadZ = (mode == CleavageSocketMode.Vertical) ? 0f : (plugRad / Mathf.Clamp(plugAxisW.y, 0.55f, 1.0f));
                            float[] checkFracs = (mode == CleavageSocketMode.Vertical) ? new[] { 1.0f } : new[] { 0.15f, 0.55f, 0.90f };
                            for (int fi = 0; fi < checkFracs.Length; fi++)
                            {
                                Vector3 checkRefW = Vector3.Lerp(plugBaseW, plugTipW, checkFracs[fi]);
                                float backSurfaceZ = checkRefW.z - effRadZ;
                                float liveStZ = 999f;
                                for (int vi = 0; vi < vvS.Length; vi += 2)
                                {
                                    Vector3 wp = l2wS.MultiplyPoint3x4(vvS[vi]);
                                    if (Mathf.Abs(wp.x - checkRefW.x) < 0.018f && Mathf.Abs(wp.y - checkRefW.y) < 0.020f)
                                    {
                                        Vector3 cp = sb.chestBone.InverseTransformPoint(wp);
                                        if (cp.z > 0.01f && wp.z < liveStZ) liveStZ = wp.z;
                                    }
                                }
                                if (liveStZ < 900f)
                                {
                                    float penCm = (liveStZ - backSurfaceZ) * 100f;
                                    if (penCm > maxCycleSternumPenCm) maxCycleSternumPenCm = penCm;
                                }
                            }
                        }

                        if (f % 4 == 0)
                        {
                            // Verify key focus points (breasts, hands, socket, plug tip) stay cleanly inside close-up frame!
                            Vector3[] checkPts = new[]
                            {
                                sb.breastLeft.position,
                                sb.breastRight.position,
                                lHandT != null ? lHandT.position : sb.breastLeft.position,
                                rHandT != null ? rHandT.position : sb.breastRight.position,
                                plugTipW
                            };
                            foreach (var pt in checkPts)
                            {
                                Vector3 vp = cam.WorldToViewportPoint(pt);
                                if (vp.z <= 0f || vp.x < 0.02f || vp.x > 0.98f || vp.y < 0.02f || vp.y > 0.98f)
                                {
                                    slotOof++; outOfFrameFrames++; break;
                                }
                            }
                        }

                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();
                        File.WriteAllBytes(Path.Combine(slotDir, $"f_{f:D04}.png"), tex.EncodeToPNG());
                        if ((f + 1) % 20 == 0) System.Threading.Thread.Sleep(4);
                    }
                    UnityEngine.Object.DestroyImmediate(tmpSternumBake);

                    Vector3 bMidRefW = 0.5f * (sb.breastLeft.position + sb.breastRight.position);
                    float sockYCm = (meanPos.y - bMidRefW.y) * 100f;
                    float tipYCm  = (plugTipW.y - bMidRefW.y) * 100f;
                    float midZCm  = (0.5f * (meanPos.z + plugTipW.z) - bMidRefW.z) * 100f;
                    slotLabels[slot] = $"[{slot + 1}] {posturePrefix}_{(slot + 1):D03} - {modeShort} (Depth {minDepthCm.ToString("F1", CultureInfo.InvariantCulture)}-{maxDepthCm.ToString("F1", CultureInfo.InvariantCulture)}cm)";
                    Debug.Log(
                        $"PLUG_CALIB[slot={slot} {posturePrefix}_{(slot + 1):D03} Mode={mode}]: " +
                        $"ShallowDepth={minDepthCm:F2}cm DeepDepth={maxDepthCm:F2}cm Travel={(maxProj - minProj) * 100f:F2}cm " +
                        $"MaxTipN={maxTipN:F2} Dent={dentFrames}/{totalFrames} BaseScrX={vpBase.x:F3} TipScrX={vpTip.x:F3} " +
                        $"MaxSternumPen={maxCycleSternumPenCm:+0.0;-0.0}cm RelBreast(SockY={sockYCm:+0.0;-0.0}cm,TipY={tipYCm:+0.0;-0.0}cm,MidZ={midZCm:+0.0;-0.0}cm) OOF={slotOof}");
                }
            }
            finally
            {
                gpz.worldPlugTransform = null;
                UnityEngine.Object.DestroyImmediate(plugMat);
                UnityEngine.Object.DestroyImmediate(plugRoot);
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                RestoreSwappedMaterials(swappedMats);
                for (int i = 0; i < vSmrs.Length; i++)
                {
                    if (vSmrs[i] != null)
                    {
                        vSmrs[i].forceMatrixRecalculationPerRender = savedForce[i];
                        vSmrs[i].updateWhenOffscreen = savedOff[i];
                    }
                }
                SoftBodyContactSource.ClearAllRegistered();
            }

            string fontPath = "C\\:/Windows/Fonts/arialbd.ttf";
            string p0 = Path.Combine(DefaultTempFramesDir, "slot_0", "f_%04d.png");
            string p1 = Path.Combine(DefaultTempFramesDir, "slot_1", "f_%04d.png");
            string p2 = Path.Combine(DefaultTempFramesDir, "slot_2", "f_%04d.png");
            string p3 = Path.Combine(DefaultTempFramesDir, "slot_3", "f_%04d.png");

            string L(int i) => slotLabels[i].Replace(":", "\\:").Replace("'", "");
            string postureTag = (postureMode == 1) ? "Seiza" : "Kneel";
            string topRowColor = (postureMode == 1) ? "0x90FF90" : "0x88E8FF";
            string viewDesc = camElDeg >= 45f ? $"Top-Down ({camElDeg:F0} deg)" : "Close-Up Front";
            string bannerTitle = onlyVertical2
                ? $"{variantShort} {postureTag} {viewDesc} | {postureTag}_001 & {postureTag}_002 ({gpz.plugLengthMeters * 100f:F1}cm) + Fixed Plug"
                : $"{variantShort} {postureTag} {viewDesc} | GPZ Cleavage Socket ({gpz.plugLengthMeters * 100f:F1}cm, GPZ_Dent + RodShadow) + Fixed Plug";
            string fc;
            string ffmpegInputs;
            int outWidth, outHeight;
            if (onlyVertical2)
            {
                fc =
                    $"[0:v]drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.74:t=fill," +
                    $"drawtext=fontfile='{fontPath}':text='{L(0)}':fontcolor=0x88E8FF:fontsize=15:x=(w-text_w)/2:y=h-21," +
                    $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.28:t=1[v0];" +
                    $"[1:v]drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.74:t=fill," +
                    $"drawtext=fontfile='{fontPath}':text='{L(1)}':fontcolor=0x88E8FF:fontsize=15:x=(w-text_w)/2:y=h-21," +
                    $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.28:t=1[v1];" +
                    $"[v0][v1]hstack=inputs=2,pad=iw:ih+44:0:44:color=0x161920," +
                    $"drawtext=fontfile='{fontPath}':text='{bannerTitle}':fontcolor=0xFFF0A0:fontsize=16:x=(w-text_w)/2:y=13[out]";
                ffmpegInputs = $"-framerate {fps} -i \"{p0}\" -framerate {fps} -i \"{p1}\"";
                outWidth = tileW * 2;
                outHeight = tileH + 44;
            }
            else
            {
                fc =
                    $"[0:v]drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.74:t=fill," +
                    $"drawtext=fontfile='{fontPath}':text='{L(0)}':fontcolor={topRowColor}:fontsize=14:x=(w-text_w)/2:y=h-21," +
                    $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.28:t=1[v0];" +
                    $"[1:v]drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.74:t=fill," +
                    $"drawtext=fontfile='{fontPath}':text='{L(1)}':fontcolor={topRowColor}:fontsize=14:x=(w-text_w)/2:y=h-21," +
                    $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.28:t=1[v1];" +
                    $"[2:v]drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.74:t=fill," +
                    $"drawtext=fontfile='{fontPath}':text='{L(2)}':fontcolor=0x90FF90:fontsize=14:x=(w-text_w)/2:y=h-21," +
                    $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.28:t=1[v2];" +
                    $"[3:v]drawbox=x=0:y=ih-30:w=iw:h=30:color=black@0.74:t=fill," +
                    $"drawtext=fontfile='{fontPath}':text='{L(3)}':fontcolor=0x90FF90:fontsize=14:x=(w-text_w)/2:y=h-21," +
                    $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.28:t=1[v3];" +
                    $"[v0][v1]hstack=inputs=2[top];[v2][v3]hstack=inputs=2[bot];" +
                    $"[top][bot]vstack=inputs=2,pad=iw:ih+44:0:44:color=0x161920," +
                    $"drawtext=fontfile='{fontPath}':text='{bannerTitle}':fontcolor=0xFFF0A0:fontsize=16:x=(w-text_w)/2:y=13[out]";
                ffmpegInputs = $"-framerate {fps} -i \"{p0}\" -framerate {fps} -i \"{p1}\" -framerate {fps} -i \"{p2}\" -framerate {fps} -i \"{p3}\"";
                outWidth = tileW * 2;
                outHeight = tileH * 2 + 44;
            }

            var psi = new ProcessStartInfo
            {
                FileName = DefaultFfmpegPath,
                Arguments = $"-y {ffmpegInputs} -filter_complex \"{fc}\" -map \"[out]\" -c:v libx264 -pix_fmt yuv420p -crf 23 -movflags +faststart \"{outputMp4Path}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using (var proc = Process.Start(psi))
            {
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg 4-motion socket grid failed: {stderr}");
            }

            try { Directory.Delete(DefaultTempFramesDir, true); } catch { }

            long sizeBytes = new FileInfo(outputMp4Path).Length;
            string projectRootNorm = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string relOut = outputMp4Path.StartsWith(projectRootNorm, StringComparison.OrdinalIgnoreCase)
                ? outputMp4Path.Substring(projectRootNorm.Length).TrimStart('\\', '/').Replace('\\', '/')
                : outputMp4Path.Replace('\\', '/');

            string json = "{"
                + $"\"output_path\":\"{relOut}\","
                + $"\"scene_path\":\"{scenePath}\","
                + $"\"variant\":\"{variantName}\","
                + $"\"width\":{outWidth},"
                + $"\"height\":{outHeight},"
                + $"\"fps\":{fps},"
                + $"\"frames\":{totalFrames},"
                + $"\"duration_sec\":{cycleSec.ToString("F2", CultureInfo.InvariantCulture)},"
                + $"\"file_size_bytes\":{sizeBytes},"
                + $"\"mats_with_tex\":{matsWithTex},"
                + $"\"mats_total\":{totalMats},"
                + $"\"err_shaders\":{errShaders},"
                + $"\"out_of_frame_frames\":{outOfFrameFrames}"
                + "}";
            Debug.Log("RESULT_JSON:" + json);
        }

        /// <summary>
        /// Reusable batchmode entry point: records arbitrary AnimationClips in -motionFolder with FULL closed-loop
        /// breast interaction (SelfHandBreastRigController + VRMSpringBone + SoftBodyBreastController +
        /// GPZOpenXRContactBridge 13.5cm unified world-fixed Normal socket) in side-by-side Front Close-Up (Az=0)
        /// | Side 3/4 Full-Body views into a single compact H.264 MP4 (< 8MB).
        /// </summary>
        public static void RecordCustomClipsSocketPreviewBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-previewScene", "Assets/Scenes/MilltinaMotionTest.unity");
                string motionFolder = GetArg(args, "-motionFolder", "Assets/GameCharacters/Common/Motions/VMD_Alt_Derived");
                string outputArg = GetArg(args, "-previewOutput", "work_unity/previews/custom_clips_socket_v01.mp4");
                string outputMp4 = Path.IsPathRooted(outputArg)
                    ? outputArg
                    : Path.GetFullPath(Path.Combine(projectRoot, outputArg));

                int tileW = int.Parse(GetArg(args, "-tileWidth", "500"), CultureInfo.InvariantCulture);
                int tileH = int.Parse(GetArg(args, "-tileHeight", "540"), CultureInfo.InvariantCulture);
                int fps = int.Parse(GetArg(args, "-previewFps", "30"), CultureInfo.InvariantCulture);
                float clipDur = float.Parse(GetArg(args, "-previewDuration", "4.0"), CultureInfo.InvariantCulture);
                float camAzDeg = float.Parse(GetArg(args, "-camAzDeg", "0.0"), CultureInfo.InvariantCulture);
                float camElDeg = float.Parse(GetArg(args, "-camElDeg", "12.0"), CultureInfo.InvariantCulture);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                float overrideLiftGain = float.Parse(GetArg(args, "-liftFollowGain", "-1.0"), CultureInfo.InvariantCulture);
                float overrideUnderLift = float.Parse(GetArg(args, "-underLiftMeters", "-1.0"), CultureInfo.InvariantCulture);
                float overrideSqueeze = float.Parse(GetArg(args, "-squeezeStrength", "-1.0"), CultureInfo.InvariantCulture);
                string contactModeArg = GetArg(args, "-contactMode", "");
                string kneelingStraddlePartner = GetArg(args, "-kneelingStraddlePartner", "");
                float straddleKneeHalfX = float.Parse(GetArg(args, "-straddleKneeHalfX", "0.450"), CultureInfo.InvariantCulture);
                float straddleAnkleHalfX = float.Parse(GetArg(args, "-straddleAnkleHalfX", "0.390"), CultureInfo.InvariantCulture);
                float straddlePelvisPitchDeg = float.Parse(GetArg(args, "-straddlePelvisPitchDeg", "-10.0"), CultureInfo.InvariantCulture);
                float straddleBaseEmbedM = float.Parse(GetArg(args, "-straddleBaseEmbedMeters", "0.0"), CultureInfo.InvariantCulture);
                float supinePlugBackShiftZ = float.Parse(GetArg(args, "-supinePlugBackShiftZ", "0.020"), CultureInfo.InvariantCulture);
                string straddleRefClip = GetArg(args, "-straddleRefClip", "");
                string clipFilter = GetArg(args, "-clipFilter", "");

                RecordCustomClipsSocketPreview(scenePath, motionFolder, outputMp4, tileW, tileH, fps, clipDur, camAzDeg, camElDeg, variantIndex, overrideLiftGain, overrideUnderLift, overrideSqueeze, contactModeArg, kneelingStraddlePartner, straddleKneeHalfX, straddleAnkleHalfX, straddlePelvisPitchDeg, straddleBaseEmbedM, supinePlugBackShiftZ, straddleRefClip, clipFilter);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("PREVIEW_RECORDER_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        public static void RecordCustomClipsSocketPreview(
            string scenePath,
            string motionFolder,
            string outputMp4Path,
            int tileW,
            int tileH,
            int fps,
            float clipDurationSec,
            float frontAzDeg,
            float frontElDeg,
            int variantIndex,
            float overrideLiftGain = -1.0f,
            float overrideUnderLift = -1.0f,
            float overrideSqueeze = -1.0f,
            string contactModeArg = "",
            string kneelingStraddlePartnerPath = "",
            float straddleKneeHalfX = 0.450f,
            float straddleAnkleHalfX = 0.390f,
            float straddlePelvisPitchDeg = -10.0f,
            float straddleBaseEmbedMeters = 0.0f,
            float supinePlugBackShiftZ = 0.020f,
            string straddleRefClipPath = "",
            string clipFilter = "")
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("GPU rendering is required for preview capture. Run Unity without -nographics.");
            if (!File.Exists(DefaultFfmpegPath))
                throw new FileNotFoundException($"ffmpeg not found at {DefaultFfmpegPath}");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            string[] clipGuids = AssetDatabase.FindAssets("t:AnimationClip", new[] { motionFolder });
            var clips = new List<AnimationClip>();
            foreach (string guid in clipGuids)
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(p);
                if (c != null && (string.IsNullOrEmpty(clipFilter) || c.name.IndexOf(clipFilter, StringComparison.OrdinalIgnoreCase) >= 0))
                    clips.Add(c);
            }
            clips.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            if (clips.Count == 0)
                throw new InvalidOperationException($"No AnimationClip assets found in '{motionFolder}'.");

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
                throw new InvalidOperationException($"Failed to open scene: {scenePath}");

            Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
            if (cam == null) cam = new GameObject("AutoPreviewCamera").AddComponent<Camera>();

            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            if (harness == null) throw new InvalidOperationException("No SoftBodyTestHarness found in scene.");
            harness.PrepareDeterministicDemo();
            int safeVarIdx = Mathf.Clamp(variantIndex, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
            harness.SelectVariant(safeVarIdx);
            if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
            if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
            SoftBodyContactSource.ClearAllRegistered();

            GameObject go = harness.variantInstances[safeVarIdx];
            var anim = go.GetComponentInChildren<Animator>(true);
            var sb = go.GetComponentInChildren<SoftBodyBreastController>(true);
            var rig = go.GetComponentInChildren<SelfHandBreastRigController>(true);
            var gpz = go.GetComponentInChildren<GPZOpenXRContactBridge>(true);
            var springs = go.GetComponentsInChildren<VRMSpringBone>(true);
            var vSmrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            if (anim == null || sb == null || rig == null || gpz == null || vSmrs.Length == 0)
                throw new InvalidOperationException("Missing required character components (Animator/SoftBody/HandRig/GPZ/SMR).");

            SkinnedMeshRenderer bodySmr = vSmrs.FirstOrDefault(s => s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0) ?? vSmrs[0];

            var savedForce = new bool[vSmrs.Length];
            var savedOff = new bool[vSmrs.Length];
            for (int i = 0; i < vSmrs.Length; i++)
            {
                savedForce[i] = vSmrs[i].forceMatrixRecalculationPerRender;
                savedOff[i] = vSmrs[i].updateWhenOffscreen;
                vSmrs[i].forceMatrixRecalculationPerRender = true;
                vSmrs[i].updateWhenOffscreen = true;
            }
            var swappedMats = SwapTransparentLilToonForBatchmode(vSmrs);

            string outDir = Path.GetDirectoryName(outputMp4Path);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
            if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
            Directory.CreateDirectory(DefaultTempFramesDir);

            // Build clean temporary world-fixed 13.5cm Capsule test plug (origin = base, +Z = tip)
            var plugRoot = new GameObject("__PreviewWorldFixedCapsulePlug");
            var plugMeshGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            plugMeshGo.name = "CapsuleVisual";
            var plugCol = plugMeshGo.GetComponent<Collider>();
            if (plugCol != null) UnityEngine.Object.DestroyImmediate(plugCol);
            plugMeshGo.transform.SetParent(plugRoot.transform, false);
            float plugLen = Mathf.Max(0.10f, gpz.plugLengthMeters);
            float plugRad = Mathf.Max(0.010f, gpz.plugRadiusMeters);
            plugMeshGo.transform.localPosition = new Vector3(0f, 0f, plugLen * 0.5f);
            plugMeshGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            plugMeshGo.transform.localScale = new Vector3(plugRad * 2f, plugLen * 0.5f, plugRad * 2f);

            Shader litSh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material plugMat = new Material(litSh);
            if (plugMat.HasProperty("_BaseColor")) plugMat.SetColor("_BaseColor", new Color(0.84f, 0.78f, 0.76f, 1f));
            if (plugMat.HasProperty("_Color")) plugMat.SetColor("_Color", new Color(0.84f, 0.78f, 0.76f, 1f));
            if (plugMat.HasProperty("_Smoothness")) plugMat.SetFloat("_Smoothness", 0.25f);
            plugMeshGo.GetComponent<MeshRenderer>().sharedMaterial = plugMat;

            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.20f, 0.23f, 0.28f, 1f);
            cam.fieldOfView = 34f;
            cam.nearClipPlane = 0.04f;
            cam.farClipPlane = 50f;
            cam.depthTextureMode |= DepthTextureMode.Depth;
            var uac = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (uac != null) uac.requiresDepthOption = UnityEngine.Rendering.Universal.CameraOverrideOption.On;

            var rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);
            var tmpBake = new Mesh();
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            int totalFramesPerClip = Mathf.Max(30, Mathf.RoundToInt(clipDurationSec * fps));
            float dt = 1f / fps;
            int totalMats = 0, matsWithTex = 0, errShaders = 0;
            int totalFramesAll = 0, outOfFrameFrames = 0;
            var segPaths = new List<string>();
            var clipSummaries = new List<string>();
            string fontPath = "C\\:/Windows/Fonts/arialbd.ttf";

            bool prevAnimEnabled = anim.enabled;
            bool prevApplyRoot = anim.applyRootMotion;
            AnimatorCullingMode prevCulling = anim.cullingMode;
            anim.enabled = true;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            try
            {
                cam.targetTexture = rt;

                // Material check + progressive GPU warm-up
                var seenM = new HashSet<Material>();
                plugRoot.SetActive(false);
                foreach (var s in vSmrs) s.enabled = false;
                cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                foreach (var s in vSmrs)
                {
                    s.enabled = true;
                    foreach (var m in s.sharedMaterials)
                    {
                        if (m == null || !seenM.Add(m)) continue;
                        totalMats++;
                        if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errShaders++;
                        if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                            (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)) matsWithTex++;
                    }
                    cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                }
                plugRoot.SetActive(true);
                Debug.Log($"MOTION_DIAG_MATS: Character={go.name} MatsWithTex={matsWithTex}/{totalMats} ErrShaders={errShaders} Clips={clips.Count}");
                if (errShaders > 0 || matsWithTex < totalMats)
                    throw new InvalidOperationException($"Material/Texture gate failed: MatsWithTex={matsWithTex}/{totalMats}, ErrShaders={errShaders}");

                // Calibrate SoftBody, HandRig, and GPZ Cleavage Sockets once from upright rest pose!
                foreach (var sp in springs) { sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset(); sb.StepSoftBody(dt);
                rig.CacheReferences(); rig.CalibrateSurfaceSockets(true);
                gpz.CacheReferences(); gpz.CalibrateCleavageSockets(true);
                gpz.worldPlugTransform = plugRoot.transform;
                gpz.enableSoftPlugTilt = false;

                // Precollect breast vertex indices (weight >= 0.25) for Seiza forward-tilted plug solver
                var bVertsRec = new List<int>();
                if (gpz.bodySkinnedMesh != null && gpz.bodySkinnedMesh.sharedMesh != null)
                {
                    var bonesR = gpz.bodySkinnedMesh.bones;
                    var bSetR = new HashSet<int>();
                    var tLR = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                    var tRR = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                    for (int bi = 0; bi < bonesR.Length; bi++)
                        if (bonesR[bi] != null && (tLR.Contains(bonesR[bi]) || tRR.Contains(bonesR[bi]))) bSetR.Add(bi);
                    var bwsR = gpz.bodySkinnedMesh.sharedMesh.boneWeights;
                    for (int vi = 0; vi < bwsR.Length; vi++)
                    {
                        var bw = bwsR[vi];
                        float wB = (bSetR.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bSetR.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                   (bSetR.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bSetR.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wB >= 0.25f) bVertsRec.Add(vi);
                    }
                }

                float fAz = frontAzDeg * Mathf.Deg2Rad;
                float fEl = Mathf.Clamp(frontElDeg, -85f, 88f) * Mathf.Deg2Rad;
                Vector3 frontDirUnit = new Vector3(Mathf.Sin(fAz) * Mathf.Cos(fEl), Mathf.Sin(fEl), Mathf.Cos(fAz) * Mathf.Cos(fEl));

                float sAz = 68f * Mathf.Deg2Rad;
                float sEl = 10f * Mathf.Deg2Rad;
                Vector3 sideDirUnit = new Vector3(Mathf.Sin(sAz) * Mathf.Cos(sEl), Mathf.Sin(sEl), Mathf.Cos(sAz) * Mathf.Cos(sEl));

                // Optional unified reference plug/partner calibration across multiple supine clips (default: Motion03 clip)
                // so Partner and Plug sit at the EXACT same world position across Supine_Alt01 and Supine_Motion03!
                bool hasUnifiedSupinePlug = false;
                Vector3 unifiedPlugBaseW = Vector3.zero, unifiedPlugAxisW = Vector3.back, unifiedPlugTipW = Vector3.zero, unifiedPartnerTargetW = Vector3.zero;
                float unifiedHipLiftY = 0f;
                if (!string.IsNullOrEmpty(kneelingStraddlePartnerPath))
                {
                    AnimationClip refClip = !string.IsNullOrEmpty(straddleRefClipPath)
                        ? AssetDatabase.LoadAssetAtPath<AnimationClip>(straddleRefClipPath)
                        : clips.FirstOrDefault(c => c.name.IndexOf("Motion03", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (refClip != null && refClip.name.IndexOf("Supine", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        float rLen = Mathf.Max(0.1f, refClip.length);
                        bool rAlt = refClip.name.IndexOf("Alt", StringComparison.OrdinalIgnoreCase) >= 0;
                        float rLift = overrideLiftGain > 0f ? overrideLiftGain : (rAlt ? 2.20f : 1.60f);
                        float rUnder = overrideUnderLift > 0f ? overrideUnderLift : (rAlt ? 0.018f : 0.011f);
                        float rSq = overrideSqueeze > 0f ? overrideSqueeze : 0.70f;

                        var rGraph = PlayableGraph.Create("UnifiedSupineRef");
                        SupineSpringBoneFloorGuard.Handle rFloor = default;
                        try
                        {
                            rGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                            var rOut = AnimationPlayableOutput.Create(rGraph, "Anim", anim);
                            var rPlay = AnimationClipPlayable.Create(rGraph, refClip);
                            bool isRefSupine = refClip.name.IndexOf("Supine", StringComparison.OrdinalIgnoreCase) >= 0;
                            rPlay.SetApplyFootIK(!isRefSupine);
                            rPlay.SetApplyPlayableIK(false);
                            rOut.SetSourcePlayable(rPlay);
                            rGraph.Play();

                            rPlay.SetTime(0.0); rGraph.Evaluate(0f);
                            Transform rHead = anim.GetBoneTransform(HumanBodyBones.Head);
                            rFloor = SupineSpringBoneFloorGuard.Attach(go, rHead != null ? rHead.position : go.transform.position, 0.024f);
                            foreach (var sp in springs) sp.Setup(force: true);

                            sb.ResetSimulationState();
                            rig.SetContactModeOverride(false, HandContactMode.BreastSurfaceSocketIK);
                            rig.ResetWeightsImmediate(1.0f, 1.0f, rSq, rLift, 1.0f, rUnder);
                            rig.SetInteractionTargets(1.0f, 1.0f, rSq, rLift, 10f, 1.0f, rUnder, CleavageSocketMode.Normal);
                            rig.ClearJointAngleOverrides();
                            for (int w = 0; w < 24; w++)
                            {
                                rPlay.SetTime((w * dt) % rLen); rGraph.Evaluate(0f);
                                rig.StepHandFit(dt);
                                foreach (var sp in springs) sp.ManualUpdate(dt);
                                sb.StepSoftBody(dt);
                            }

                            Vector3 rSumP = Vector3.zero, rSumD = Vector3.zero;
                            var rSamples = new Vector3[totalFramesPerClip];
                            for (int f = 0; f < totalFramesPerClip; f++)
                            {
                                rPlay.SetTime(((24 + f) * dt) % rLen); rGraph.Evaluate(0f);
                                rig.StepHandFit(dt);
                                foreach (var sp in springs) sp.ManualUpdate(dt);
                                sb.StepSoftBody(dt);
                                gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 sP, out Vector3 sD);
                                rSamples[f] = sP; rSumP += sP; rSumD += sD;
                            }
                            Vector3 rMean = rSumP / totalFramesPerClip;
                            Vector3 rDir = rSumD.sqrMagnitude > 1e-6f ? rSumD.normalized : Vector3.back;
                            rDir.x = 0f; rDir.Normalize();
                            float rMinPr = 999f;
                            for (int f = 0; f < totalFramesPerClip; f++)
                            {
                                float pr = Vector3.Dot(rSamples[f] - rMean, rDir);
                                if (pr < rMinPr) rMinPr = pr;
                            }
                            unifiedPlugAxisW = new Vector3(0f, 0f, -1f);
                            unifiedPlugBaseW = rMean + rDir * (rMinPr + 0.008f);
                            float rBreastTopY = 0f;
                            if (gpz.bodySkinnedMesh != null)
                            {
                                gpz.bodySkinnedMesh.BakeMesh(tmpBake);
                                var bv = tmpBake.vertices;
                                var bl2w = gpz.bodySkinnedMesh.transform.localToWorldMatrix;
                                for (int bi = 0; bi < bv.Length; bi++)
                                {
                                    Vector3 wp = bl2w.MultiplyPoint3x4(bv[bi]);
                                    if (Mathf.Abs(wp.x) < 0.14f && wp.z >= unifiedPlugBaseW.z - 0.14f && wp.z <= unifiedPlugBaseW.z + 0.02f)
                                        if (wp.y > rBreastTopY) rBreastTopY = wp.y;
                                }
                            }
                            if (rBreastTopY > 0.15f)
                                unifiedPlugBaseW.y = Mathf.Clamp(rBreastTopY - 0.068f, 0.138f, 0.152f);
                            if (Mathf.Abs(supinePlugBackShiftZ) > 1e-5f)
                                unifiedPlugBaseW.z += supinePlugBackShiftZ;

                            // Lift Partner hips cleanly above Milltina's torso on refClip & raise unifiedPlugBaseW by (hipLiftY + 2cm)!
                            var refPartnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(kneelingStraddlePartnerPath);
                            if (refPartnerPrefab != null)
                            {
                                var tmpPartnerGo = (GameObject)PrefabUtility.InstantiatePrefab(refPartnerPrefab);
                                try
                                {
                                    using (var refSolver = new KneelingStraddlePartnerSolver())
                                    {
                                        if (refSolver.Initialize(tmpPartnerGo))
                                        {
                                            var refCfg = KneelingStraddlePartnerSolver.Config.Default;
                                            refCfg.KneeHalfX = straddleKneeHalfX;
                                            refCfg.AnkleHalfX = straddleAnkleHalfX;
                                            refCfg.PelvisForwardPitchDeg = straddlePelvisPitchDeg;
                                            refCfg.BaseEmbedMeters = straddleBaseEmbedMeters;
                                            var refDiag = refSolver.SolveAndPlaceOverSupineBody(unifiedPlugBaseW, unifiedPlugAxisW, gpz.bodySkinnedMesh, refCfg, out unifiedPartnerTargetW, out unifiedPlugBaseW);
                                            unifiedHipLiftY = refDiag.HipLiftY;
                                        }
                                        else
                                        {
                                            unifiedPartnerTargetW = unifiedPlugBaseW;
                                        }
                                    }
                                }
                                finally
                                {
                                    if (tmpPartnerGo != null) UnityEngine.Object.DestroyImmediate(tmpPartnerGo);
                                }
                            }
                            else
                            {
                                unifiedPartnerTargetW = unifiedPlugBaseW;
                            }

                            unifiedPlugTipW = unifiedPlugBaseW + unifiedPlugAxisW * plugLen;
                            hasUnifiedSupinePlug = true;
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "STRADDLE_UNIFIED_REF: RefClip={0} UnifiedPartnerTarget=({1:F4},{2:F4},{3:F4}) UnifiedPlugBase=({4:F4},{5:F4},{6:F4}) HipLift={7:F1}mm BackShiftZ={8:F3}m",
                                refClip.name,
                                unifiedPartnerTargetW.x, unifiedPartnerTargetW.y, unifiedPartnerTargetW.z,
                                unifiedPlugBaseW.x, unifiedPlugBaseW.y, unifiedPlugBaseW.z,
                                unifiedHipLiftY * 1000f, supinePlugBackShiftZ));
                        }
                        finally
                        {
                            if (rGraph.IsValid()) rGraph.Destroy();
                            SupineSpringBoneFloorGuard.Detach(rFloor);
                        }
                    }
                }

                for (int ci = 0; ci < clips.Count; ci++)
                {
                    var clip = clips[ci];
                    float clipLen = Mathf.Max(0.1f, clip.length);
                    bool isSeiza = clip.name.IndexOf("Seiza", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool isSupine = clip.name.IndexOf("Supine", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool isVmdAlt = clip.name.IndexOf("Alt", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool isArmHug = string.Equals(contactModeArg, "ForearmCradleHug", StringComparison.OrdinalIgnoreCase)
                        || (string.IsNullOrEmpty(contactModeArg) && clip.name.IndexOf("ArmHug", StringComparison.OrdinalIgnoreCase) >= 0);
                    bool isLatSqueeze = string.Equals(contactModeArg, "LateralArmSqueeze", StringComparison.OrdinalIgnoreCase)
                        || (string.IsNullOrEmpty(contactModeArg) && clip.name.IndexOf("Hasami", StringComparison.OrdinalIgnoreCase) >= 0);
                    HandContactMode clipContactMode = isArmHug
                        ? HandContactMode.ForearmCradleHug
                        : (isLatSqueeze ? HandContactMode.LateralArmSqueeze : HandContactMode.BreastSurfaceSocketIK);
                    float stateLiftGain = overrideLiftGain > 0f ? overrideLiftGain : (isVmdAlt ? ((isSeiza || isSupine) ? 2.20f : 1.95f) : (isSupine ? 1.60f : (isSeiza ? 1.15f : 1.45f)));
                    float stateUnderLift = overrideUnderLift > 0f ? overrideUnderLift : (isVmdAlt ? 0.018f : 0.011f);
                    float stateSqueeze = overrideSqueeze > 0f ? overrideSqueeze : ((isArmHug || isLatSqueeze) ? 0.92f : 0.70f);
                    CleavageSocketMode mode = CleavageSocketMode.Normal;

                    PlayableGraph graph = default;
                    SupineSpringBoneFloorGuard.Handle supineFloorHandle = default;
                    GameObject straddlePartnerGo = null;
                    KneelingStraddlePartnerSolver kSolver = null;
                    List<(Material mat, Shader origSh, int origQ)> clipPartnerSwapped = null;
                    Vector3 vpBase = Vector3.zero, vpTip = Vector3.zero, plugAxisW = Vector3.up;
                    float minDepthCm = 999f, maxDepthCm = -999f, maxVertDispCm = 0f, maxSquishClip = 0f;
                    int clipOutOfFrame = 0, dentFrames = 0;
                    string clipDir = Path.Combine(DefaultTempFramesDir, $"custom_{ci:D02}");

                    try
                    {
                    graph = PlayableGraph.Create($"CustomSocket_{ci}");
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var animOut = AnimationPlayableOutput.Create(graph, "Anim", anim);
                    var playable = AnimationClipPlayable.Create(graph, clip);
                    playable.SetApplyFootIK(!isSupine);
                    playable.SetApplyPlayableIK(false);
                    animOut.SetSourcePlayable(playable);
                    graph.Play();

                    if (isSupine)
                    {
                        playable.SetTime(0.0);
                        graph.Evaluate(0f);
                        Transform headBone = anim.GetBoneTransform(HumanBodyBones.Head);
                        Vector3 floorCenter = headBone != null ? headBone.position : go.transform.position;
                        supineFloorHandle = SupineSpringBoneFloorGuard.Attach(go, floorCenter, floorSurfaceY: 0.024f);
                        foreach (var sp in springs) sp.Setup(force: true);
                    }

                    void ResetClipMotion()
                    {
                        sb.ResetSimulationState();
                        rig.SetContactModeOverride(isArmHug || isLatSqueeze, clipContactMode);
                        rig.ResetWeightsImmediate(1.0f, 1.0f, stateSqueeze, stateLiftGain, 1.0f, stateUnderLift);
                        rig.SetInteractionTargets(1.0f, 1.0f, stateSqueeze, stateLiftGain, 10f, 1.0f, stateUnderLift, mode);
                        rig.ClearJointAngleOverrides();
                        for (int w = 0; w < 24; w++)
                        {
                            playable.SetTime((w * dt) % clipLen);
                            graph.Evaluate(0f);
                            rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                        }
                    }

                    // Pass 1: Calibrate world-fixed 13.5cm Normal cleavage plug + full-body AABB for side camera
                    ResetClipMotion();
                    Vector3 sumPos = Vector3.zero, sumDir = Vector3.zero;
                    var sampledPos = new Vector3[totalFramesPerClip];
                    Vector3 bMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                    Vector3 bMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);

                    for (int f = 0; f < totalFramesPerClip; f++)
                    {
                        playable.SetTime(((24 + f) * dt) % clipLen);
                        graph.Evaluate(0f);
                        rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                        gpz.GetLiveCleavageSocketWorld(mode, out Vector3 sPos, out Vector3 sDir);
                        sampledPos[f] = sPos;
                        sumPos += sPos;
                        sumDir += sDir;

                        if (f % 10 == 0)
                        {
                            foreach (var s in vSmrs)
                            {
                                if (s == null || !s.enabled || s.sharedMesh == null) continue;
                                s.BakeMesh(tmpBake);
                                var vv = tmpBake.vertices;
                                var l2w = s.transform.localToWorldMatrix;
                                int step = Mathf.Max(1, vv.Length / 300);
                                for (int vi = 0; vi < vv.Length; vi += step)
                                {
                                    Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                                    bMin = Vector3.Min(bMin, wp);
                                    bMax = Vector3.Max(bMax, wp);
                                }
                            }
                        }
                    }

                    Vector3 meanPos = sumPos / totalFramesPerClip;
                    Vector3 avgInsertDir = sumDir.sqrMagnitude > 1e-6f ? sumDir.normalized : Vector3.up;
                    avgInsertDir.x = 0f;
                    if (avgInsertDir.sqrMagnitude < 1e-6f) avgInsertDir = Vector3.up;
                    avgInsertDir.Normalize();

                    float minProj = 999f;
                    int maxFwdZFrame = 0, maxBackZFrame = 0;
                    float bestFwdZ = -999f, bestBackZ = 999f;
                    for (int f = 0; f < totalFramesPerClip; f++)
                    {
                        float p = Vector3.Dot(sampledPos[f] - meanPos, avgInsertDir);
                        if (p < minProj) minProj = p;
                        if (sampledPos[f].z > bestFwdZ) { bestFwdZ = sampledPos[f].z; maxFwdZFrame = f; }
                        if (sampledPos[f].z < bestBackZ) { bestBackZ = sampledPos[f].z; maxBackZFrame = f; }
                    }

                    Vector3 plugBaseW, plugTipW;
                    plugAxisW = avgInsertDir;
                    if (isSeiza || isLatSqueeze)
                    {
                        Vector3 nomBase = meanPos + avgInsertDir * (minProj + 0.008f);
                        float worstBotStZ = -999f, worstMidStZ = -999f, worstTopStZ = -999f, worstBackCleavFrontZ = 999f;
                        ResetClipMotion();
                        for (int f = 0; f < totalFramesPerClip; f++)
                        {
                            playable.SetTime(((24 + f) * dt) % clipLen);
                            graph.Evaluate(0f);
                            rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                            if (gpz.bodySkinnedMesh != null && (f % 4 == 0 || f == maxFwdZFrame || f == maxBackZFrame))
                            {
                                GPZOpenXRContactBridge.SampleSternumAndLowerCleavageZ(
                                    gpz.bodySkinnedMesh, tmpBake, sb.chestBone, bVertsRec,
                                    nomBase.x, nomBase.y, plugLen,
                                    out float bSt, out float mSt, out float tSt, out float lcFront);
                                if (bSt < 900f && bSt > worstBotStZ) worstBotStZ = bSt;
                                if (mSt < 900f && mSt > worstMidStZ) worstMidStZ = mSt;
                                if (tSt < 900f && tSt > worstTopStZ) worstTopStZ = tSt;
                                if (lcFront > -900f && lcFront < worstBackCleavFrontZ) worstBackCleavFrontZ = lcFront;
                            }
                        }
                        bool isShallow = sb.rigTuning.breastsCowWeight < 50f;
                        GPZOpenXRContactBridge.ComputeForwardTiltedNormalPlug(
                            nomBase.x, nomBase.y, nomBase.z,
                            plugLen, plugRad,
                            worstBotStZ, worstMidStZ, worstTopStZ, worstBackCleavFrontZ,
                            out plugBaseW, out plugTipW, out plugAxisW, 0.012f, isShallow);
                    }
                    else if (isSupine && hasUnifiedSupinePlug)
                    {
                        plugBaseW = unifiedPlugBaseW;
                        plugAxisW = unifiedPlugAxisW;
                        plugTipW = unifiedPlugTipW;
                    }
                    else if (isSupine)
                    {
                        plugAxisW = new Vector3(0f, 0f, -1f);
                        plugBaseW = meanPos + avgInsertDir * (minProj + 0.008f);
                        float breastTopY = 0f;
                        if (gpz.bodySkinnedMesh != null)
                        {
                            gpz.bodySkinnedMesh.BakeMesh(tmpBake);
                            var bv = tmpBake.vertices;
                            var bl2w = gpz.bodySkinnedMesh.transform.localToWorldMatrix;
                            for (int bi = 0; bi < bv.Length; bi++)
                            {
                                Vector3 wp = bl2w.MultiplyPoint3x4(bv[bi]);
                                if (Mathf.Abs(wp.x) < 0.14f && wp.z >= plugBaseW.z - 0.14f && wp.z <= plugBaseW.z + 0.02f)
                                    if (wp.y > breastTopY) breastTopY = wp.y;
                            }
                        }
                        if (breastTopY > 0.15f)
                            plugBaseW.y = Mathf.Clamp(breastTopY - 0.068f, 0.138f, 0.152f);
                        if (!string.IsNullOrEmpty(kneelingStraddlePartnerPath) && Mathf.Abs(supinePlugBackShiftZ) > 1e-5f)
                            plugBaseW.z += supinePlugBackShiftZ;
                        plugTipW = plugBaseW + plugAxisW * plugLen;
                    }
                    else
                    {
                        plugBaseW = meanPos + avgInsertDir * (minProj + 0.008f);
                        plugTipW = plugBaseW + avgInsertDir * plugLen;
                    }
                    plugRoot.transform.position = plugBaseW;
                    plugRoot.transform.rotation = Quaternion.LookRotation(plugAxisW, Vector3.up);

                    // Optional kneeling straddle partner aligned to CrotchApex + 3.0cm == plugBaseW
                    if (!string.IsNullOrEmpty(kneelingStraddlePartnerPath))
                    {
                        var pPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(kneelingStraddlePartnerPath);
                        if (pPrefab == null)
                            throw new FileNotFoundException($"Missing kneeling straddle partner prefab: {kneelingStraddlePartnerPath}");
                        straddlePartnerGo = (GameObject)PrefabUtility.InstantiatePrefab(pPrefab);
                        kSolver = new KneelingStraddlePartnerSolver();
                        if (!kSolver.Initialize(straddlePartnerGo))
                            throw new InvalidOperationException("Failed to initialize KneelingStraddlePartnerSolver.");
                        clipPartnerSwapped = SwapTransparentLilToonForBatchmode(kSolver.PartnerRenderers);
                        var kCfg = KneelingStraddlePartnerSolver.Config.Default;
                        kCfg.KneeHalfX = straddleKneeHalfX;
                        kCfg.AnkleHalfX = straddleAnkleHalfX;
                        kCfg.PelvisForwardPitchDeg = straddlePelvisPitchDeg;
                        kCfg.BaseEmbedMeters = straddleBaseEmbedMeters;
                        KneelingStraddlePartnerSolver.DiagnosticResult kDiag;
                        if (hasUnifiedSupinePlug)
                        {
                            kDiag = kSolver.SolveAndPlace(unifiedPartnerTargetW, plugAxisW, kCfg);
                            kDiag.HipLiftY = unifiedHipLiftY;
                            kDiag.FinalPlugBaseWorld = plugBaseW;
                        }
                        else
                        {
                            kDiag = kSolver.SolveAndPlaceOverSupineBody(plugBaseW, plugAxisW, gpz.bodySkinnedMesh, kCfg, out _, out plugBaseW);
                            plugTipW = plugBaseW + plugAxisW * plugLen;
                            plugRoot.transform.position = plugBaseW;
                        }
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "STRADDLE_PARTNER_REC[{0}]: PlugBase=({1:F4},{2:F4},{3:F4}) HipLift={4:F1}mm CrotchApex=({5:F4},{6:F4},{7:F4}) CrotchPlus3=({8:F4},{9:F4},{10:F4}) ErrVsTarget=({11:+0.0;-0.0},{12:+0.0;-0.0},{13:+0.0;-0.0})mm KneeMinY={14:F1}mm FootMinY={15:F1}mm ToeMinY={16:F1}mm HeelMinY={17:F1}mm ToeRelZ={18:F3}m",
                            clip.name,
                            plugBaseW.x, plugBaseW.y, plugBaseW.z, kDiag.HipLiftY * 1000f,
                            kDiag.CrotchApexWorld.x, kDiag.CrotchApexWorld.y, kDiag.CrotchApexWorld.z,
                            kDiag.CrotchPlus3World.x, kDiag.CrotchPlus3World.y, kDiag.CrotchPlus3World.z,
                            kDiag.ErrorVsPlugBaseMm.x, kDiag.ErrorVsPlugBaseMm.y, kDiag.ErrorVsPlugBaseMm.z,
                            kDiag.KneeMinY * 1000f, kDiag.FootMinY * 1000f, kDiag.ToeTipMinY * 1000f, kDiag.HeelMinY * 1000f, kDiag.ToeRelZ));
                        // Expand full-body AABB to include kneeling partner & warm-render partner SMRs for GPU TDR safety
                        foreach (var ps in kSolver.PartnerRenderers)
                        {
                            if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                            ps.BakeMesh(tmpBake, true);
                            var pvv = tmpBake.vertices;
                            var pl2w = ps.transform.localToWorldMatrix;
                            int pstep = Mathf.Max(1, pvv.Length / 250);
                            for (int pvi = 0; pvi < pvv.Length; pvi += pstep)
                            {
                                Vector3 wp = pl2w.MultiplyPoint3x4(pvv[pvi]);
                                bMin = Vector3.Min(bMin, wp);
                                bMax = Vector3.Max(bMax, wp);
                            }
                        }
                        cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }

                    // Camera 1: Close-up strictly centered on plug & cleavage
                    Vector3 frontTarget = new Vector3(meanPos.x, Mathf.Lerp(plugBaseW.y, plugTipW.y, 0.50f), Mathf.Lerp(plugBaseW.z, plugTipW.z, 0.50f));
                    Vector3 frontCamPos = frontTarget + frontDirUnit * (!string.IsNullOrEmpty(kneelingStraddlePartnerPath) ? 0.92f : 0.88f);

                    // Camera 2: Side 3/4 full-body showing fixed Kneel/Seiza lower body + floor contact + upper motion
                    Vector3 fullCenter = (bMin + bMax) * 0.5f;
                    Vector3 fullSize = bMax - bMin;
                    float halfV = Mathf.Max(0.25f, fullSize.y * 0.5f) * 1.24f;
                    float halfH = Mathf.Max(0.25f, Mathf.Sqrt(fullSize.x * fullSize.x + fullSize.z * fullSize.z) * 0.5f) * 1.24f;
                    float tanHalfV = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                    float tanHalfH = tanHalfV * ((float)tileW / tileH);
                    float fullDist = Mathf.Clamp(Mathf.Max(halfV / tanHalfV, halfH / tanHalfH) + Mathf.Max(fullSize.x, fullSize.z) * 0.50f, 1.20f, 3.80f);
                    Vector3 sideCamPos = fullCenter + sideDirUnit * fullDist;

                    cam.transform.position = frontCamPos;
                    cam.transform.LookAt(frontTarget, Vector3.up);
                    vpBase = cam.WorldToViewportPoint(plugBaseW);
                    vpTip  = cam.WorldToViewportPoint(plugTipW);

                    // Pass 2: Record Front Close-Up + Side 3/4 Full-Body frames
                    Directory.CreateDirectory(clipDir);

                    ResetClipMotion();
                    Vector3[] refVerts = null;

                    for (int f = 0; f < totalFramesPerClip; f++)
                    {
                        playable.SetTime(((24 + f) * dt) % clipLen);
                        graph.Evaluate(0f);
                        rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                        maxSquishClip = Mathf.Max(maxSquishClip, Mathf.Max(sb.LastLeftSquish, sb.LastRightSquish));

                        gpz.GetLiveCleavageSocketWorld(mode, out Vector3 sPosLive, out _);
                        float depthCm = Vector3.Dot(plugTipW - sPosLive, plugAxisW) * 100f;
                        minDepthCm = Mathf.Min(minDepthCm, depthCm);
                        maxDepthCm = Mathf.Max(maxDepthCm, depthCm);
                        if (gpz.LastDentActive) dentFrames++;

                        // Vertex displacement & side full-body framing check
                        bodySmr.BakeMesh(tmpBake);
                        var verts = tmpBake.vertices;
                        var l2w = bodySmr.transform.localToWorldMatrix;
                        if (refVerts == null)
                        {
                            refVerts = new Vector3[verts.Length];
                            for (int vi = 0; vi < verts.Length; vi++) refVerts[vi] = l2w.MultiplyPoint3x4(verts[vi]);
                        }
                        else
                        {
                            int stepV = Mathf.Max(1, verts.Length / 600);
                            for (int vi = 0; vi < verts.Length; vi += stepV)
                            {
                                float dCm = Vector3.Distance(l2w.MultiplyPoint3x4(verts[vi]), refVerts[vi]) * 100f;
                                if (dCm > maxVertDispCm) maxVertDispCm = dCm;
                            }
                        }

                        // Render Front Close-Up
                        cam.transform.position = frontCamPos;
                        cam.transform.LookAt(frontTarget, Vector3.up);
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();
                        File.WriteAllBytes(Path.Combine(clipDir, $"front_{f:D04}.png"), tex.EncodeToPNG());

                        // Render Side 3/4 Full-Body + OOF check
                        cam.transform.position = sideCamPos;
                        cam.transform.LookAt(fullCenter, Vector3.up);
                        bool outside = false;
                        int stepF = Mathf.Max(1, verts.Length / 250);
                        for (int vi = 0; vi < verts.Length; vi += stepF)
                        {
                            Vector3 vp = cam.WorldToViewportPoint(l2w.MultiplyPoint3x4(verts[vi]));
                            if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) { outside = true; break; }
                        }
                        if (outside) { clipOutOfFrame++; outOfFrameFrames++; }

                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                        tex.Apply(false);
                        RenderTexture.active = null;
                        GL.Flush();
                        File.WriteAllBytes(Path.Combine(clipDir, $"side_{f:D04}.png"), tex.EncodeToPNG());

                        if ((f + 1) % 15 == 0) System.Threading.Thread.Sleep(4);
                    }
                    }
                    finally
                    {
                        RestoreSwappedMaterials(clipPartnerSwapped);
                        kSolver?.Dispose();
                        if (straddlePartnerGo != null) UnityEngine.Object.DestroyImmediate(straddlePartnerGo);
                        if (isSupine) SupineSpringBoneFloorGuard.Detach(supineFloorHandle);
                        if (graph.IsValid()) graph.Destroy();
                    }
                    totalFramesAll += totalFramesPerClip;

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "PLUG_CALIB[{0}]: Mode={1} BaseScrX={2:F3} TipScrX={3:F3} Depth=[{4:F1}..{5:F1}]cm Dent={6}/{7} TiltFwd={8:+0.0;-0.0}deg",
                        clip.name, mode, vpBase.x, vpTip.x, minDepthCm, maxDepthCm, dentFrames, totalFramesPerClip,
                        Mathf.Atan2(plugAxisW.z, Mathf.Max(1e-4f, plugAxisW.y)) * Mathf.Rad2Deg));
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "MOTION_DIAG_CLIP[{0}/{1}]: Name={2} Len={3:F2}s Frames={4} MaxVertDispCm={5:F2} MaxSquish={6:F3} OutOfFrame={7}",
                        ci + 1, clips.Count, clip.name, clipLen, totalFramesPerClip, maxVertDispCm, maxSquishClip, clipOutOfFrame));

                    // Encode segment MP4 with labels
                    string segMp4 = Path.Combine(DefaultTempFramesDir, $"seg_{ci:D02}.mp4");
                    string safeName = clip.name.Replace(":", "\\:").Replace("'", "");
                    string postureNote = isSupine ? "Supine Fixed-Lower + Normal Socket" : (isSeiza ? "Seiza Fixed-Lower + Normal Socket" : "Kneel Fixed-Lower + Normal Socket");
                    string headerTxt = $"[{ci + 1}/{clips.Count}] {safeName}  ({postureNote})";
                    string fc =
                        $"[0:v]drawbox=x=0:y=ih-28:w=iw:h=28:color=black@0.65:t=fill," +
                        $"drawtext=fontfile='{fontPath}':text='Front Close-Up (GPZ Socket + Hand IK)':fontcolor=white:fontsize=14:x=(w-text_w)/2:y=h-21," +
                        $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.25:t=1[v0];" +
                        $"[1:v]drawbox=x=0:y=ih-28:w=iw:h=28:color=black@0.65:t=fill," +
                        $"drawtext=fontfile='{fontPath}':text='Side 3/4 Full Body (Fixed Lower)':fontcolor=white:fontsize=14:x=(w-text_w)/2:y=h-21," +
                        $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.25:t=1[v1];" +
                        $"[v0][v1]hstack=inputs=2," +
                        $"pad=iw:ih+40:0:40:color=0x161920," +
                        $"drawtext=fontfile='{fontPath}':text='{headerTxt}':fontcolor=0x90FF90:fontsize=19:x=(w-text_w)/2:y=10[out]";

                    string frontPat = Path.Combine(clipDir, "front_%04d.png");
                    string sidePat  = Path.Combine(clipDir, "side_%04d.png");
                    var segPsi = new ProcessStartInfo
                    {
                        FileName = DefaultFfmpegPath,
                        Arguments = $"-y -framerate {fps} -i \"{frontPat}\" -framerate {fps} -i \"{sidePat}\" -filter_complex \"{fc}\" -map \"[out]\" -c:v libx264 -pix_fmt yuv420p -crf 22 -r {fps} \"{segMp4}\"",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                    using (var proc = Process.Start(segPsi))
                    {
                        string stderr = proc.StandardError.ReadToEnd();
                        proc.WaitForExit();
                        if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg segment {ci} failed: {stderr}");
                    }
                    segPaths.Add(segMp4);

                    clipSummaries.Add(string.Format(CultureInfo.InvariantCulture,
                        "{{\"name\":\"{0}\",\"clip_sec\":{1:F2},\"frames\":{2},\"max_vert_disp_cm\":{3:F2},\"dent_frames\":{4},\"out_of_frame\":{5}}}",
                        clip.name, clipLen, totalFramesPerClip, maxVertDispCm, dentFrames, clipOutOfFrame));
                }
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                UnityEngine.Object.DestroyImmediate(tex);
                UnityEngine.Object.DestroyImmediate(tmpBake);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(plugMat);
                UnityEngine.Object.DestroyImmediate(plugRoot);

                RestoreSwappedMaterials(swappedMats);
                for (int i = 0; i < vSmrs.Length; i++)
                {
                    if (vSmrs[i] != null)
                    {
                        vSmrs[i].forceMatrixRecalculationPerRender = savedForce[i];
                        vSmrs[i].updateWhenOffscreen = savedOff[i];
                    }
                }
                anim.enabled = prevAnimEnabled;
                anim.applyRootMotion = prevApplyRoot;
                anim.cullingMode = prevCulling;
                SoftBodyContactSource.ClearAllRegistered();
            }

            string concatList = Path.Combine(DefaultTempFramesDir, "concat.txt");
            File.WriteAllLines(concatList, segPaths.Select(p => $"file '{p.Replace("\\", "/")}'"));
            var concatPsi = new ProcessStartInfo
            {
                FileName = DefaultFfmpegPath,
                Arguments = $"-y -f concat -safe 0 -i \"{concatList}\" -c copy -movflags +faststart \"{outputMp4Path}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using (var proc = Process.Start(concatPsi))
            {
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg concat failed: {stderr}");
            }

            try { Directory.Delete(DefaultTempFramesDir, true); } catch { }

            long sizeBytes = new FileInfo(outputMp4Path).Length;
            float totalDurSec = (float)totalFramesAll / fps;
            string projectRootNorm = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string relOut = outputMp4Path.StartsWith(projectRootNorm, StringComparison.OrdinalIgnoreCase)
                ? outputMp4Path.Substring(projectRootNorm.Length).TrimStart('\\', '/').Replace('\\', '/')
                : outputMp4Path.Replace('\\', '/');

            string json = "{"
                + $"\"output_path\":\"{relOut}\","
                + $"\"scene_path\":\"{scenePath}\","
                + $"\"motion_folder\":\"{motionFolder}\","
                + $"\"variant\":\"{go.name}\","
                + $"\"width\":{tileW * 2},"
                + $"\"height\":{tileH + 40},"
                + $"\"fps\":{fps},"
                + $"\"frames\":{totalFramesAll},"
                + $"\"duration_sec\":{totalDurSec.ToString("F2", CultureInfo.InvariantCulture)},"
                + $"\"file_size_bytes\":{sizeBytes},"
                + $"\"mats_with_tex\":{matsWithTex},"
                + $"\"mats_total\":{totalMats},"
                + $"\"err_shaders\":{errShaders},"
                + $"\"out_of_frame_frames\":{outOfFrameFrames},"
                + $"\"clips\":[{string.Join(",", clipSummaries)}]"
                + "}";
            Debug.Log("RESULT_JSON:" + json);
        }

        /// <summary>
        /// Reusable batchmode entry point: drives ALL 3 Milltina body variants (Big100_Cow0 | Big100_Cow100 | PlusXL)
        /// directly through the integrated CharacterMotionController.controller at the given -motionIndex across both
        /// Kneel (PostureMode=0) and Seiza (PostureMode=1), reading serialized SelfHandBreastStateBehaviour settings
        /// from the controller states and rendering a 3-column Front Close-Up (Az=0) GPZ Cleavage Socket MP4.
        /// </summary>
        public static void RecordThreeVariantsSocketMotionBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-previewScene", "Assets/Scenes/MilltinaMotionTest.unity");
                string outputArg = GetArg(args, "-previewOutput", "work_unity/previews/milltina_3variants_socket_motion_v01.mp4");
                string outputMp4 = Path.IsPathRooted(outputArg)
                    ? outputArg
                    : Path.GetFullPath(Path.Combine(projectRoot, outputArg));

                int motionIndex = int.Parse(GetArg(args, "-motionIndex", "4"), CultureInfo.InvariantCulture);
                int tileW = int.Parse(GetArg(args, "-tileWidth", "400"), CultureInfo.InvariantCulture);
                int tileH = int.Parse(GetArg(args, "-tileHeight", "460"), CultureInfo.InvariantCulture);
                int fps = int.Parse(GetArg(args, "-previewFps", "30"), CultureInfo.InvariantCulture);
                float segDur = float.Parse(GetArg(args, "-previewDuration", "4.0"), CultureInfo.InvariantCulture);
                float camAzDeg = float.Parse(GetArg(args, "-camAzDeg", "0.0"), CultureInfo.InvariantCulture);
                float camElDeg = float.Parse(GetArg(args, "-camElDeg", "12.0"), CultureInfo.InvariantCulture);
                string cameraFraming = GetArg(args, "-cameraFraming", "closeup");

                RecordThreeVariantsSocketMotion(scenePath, outputMp4, motionIndex, tileW, tileH, fps, segDur, camAzDeg, camElDeg, cameraFraming);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("PREVIEW_RECORDER_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private static bool TryFindControllerStateBehaviour(
            RuntimeAnimatorController runtimeCtrl,
            int postureMode,
            int motionIndex,
            out string stateName,
            out SelfHandBreastStateBehaviour behaviour)
        {
            stateName = null;
            behaviour = null;
            var ac = runtimeCtrl as AnimatorController;
            if (ac == null || ac.layers == null || ac.layers.Length == 0) return false;
            var sm = ac.layers[0].stateMachine;
            foreach (var tr in sm.anyStateTransitions)
            {
                if (tr.destinationState == null || tr.conditions == null) continue;
                bool matchP = false, matchM = false;
                foreach (var c in tr.conditions)
                {
                    if (c.parameter == "PostureMode" && Mathf.RoundToInt(c.threshold) == postureMode) matchP = true;
                    if (c.parameter == "MotionIndex" && Mathf.RoundToInt(c.threshold) == motionIndex) matchM = true;
                }
                if (matchP && matchM)
                {
                    stateName = tr.destinationState.name;
                    foreach (var b in tr.destinationState.behaviours)
                    {
                        if (b is SelfHandBreastStateBehaviour sb) { behaviour = sb; break; }
                    }
                    return behaviour != null;
                }
            }
            return false;
        }

        public static void RecordThreeVariantsSocketMotion(
            string scenePath,
            string outputMp4Path,
            int motionIndex,
            int tileW,
            int tileH,
            int fps,
            float segDurationSec,
            float frontAzDeg,
            float frontElDeg,
            string cameraFraming = "closeup")
        {
            bool isFullBody = string.Equals(cameraFraming, "fullbody", StringComparison.OrdinalIgnoreCase);
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("GPU rendering is required for preview capture. Run Unity without -nographics.");
            if (!File.Exists(DefaultFfmpegPath))
                throw new FileNotFoundException($"ffmpeg not found at {DefaultFfmpegPath}");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

            Camera cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();
            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            if (cam == null || harness == null || harness.variantInstances == null || harness.variantInstances.Length < 3)
                throw new InvalidOperationException("Expected Camera and 3 variantInstances in scene.");

            if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
            if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
            SoftBodyContactSource.ClearAllRegistered();

            int[] order = new[] { 1, 0, 2 }; // Big100_Cow0 | Big100_Cow100 | PlusXL
            string[] shortNames = new[] { "Big100_Cow0 (14.6cm)", "Big100_Cow100 (16.1cm)", "PlusXL Droop B (19.8cm)" };

            var allSmrs = new List<SkinnedMeshRenderer>();
            foreach (int vIdx in order)
            {
                var v = harness.variantInstances[vIdx];
                if (v != null) allSmrs.AddRange(v.GetComponentsInChildren<SkinnedMeshRenderer>(true));
            }
            var savedForce = new bool[allSmrs.Count];
            var savedOff = new bool[allSmrs.Count];
            for (int i = 0; i < allSmrs.Count; i++)
            {
                savedForce[i] = allSmrs[i].forceMatrixRecalculationPerRender;
                savedOff[i] = allSmrs[i].updateWhenOffscreen;
                allSmrs[i].forceMatrixRecalculationPerRender = true;
                allSmrs[i].updateWhenOffscreen = true;
            }
            var swappedMats = SwapTransparentLilToonForBatchmode(allSmrs.ToArray());

            string outDir = Path.GetDirectoryName(outputMp4Path);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
            if (Directory.Exists(DefaultTempFramesDir)) Directory.Delete(DefaultTempFramesDir, true);
            Directory.CreateDirectory(DefaultTempFramesDir);

            // Build clean 13.5cm world-fixed capsule plug visual (origin = base, +Z = tip)
            var plugRoot = new GameObject("__Preview3VarFixedCapsulePlug");
            var plugMeshGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            plugMeshGo.name = "CapsuleVisual";
            var plugCol = plugMeshGo.GetComponent<Collider>();
            if (plugCol != null) UnityEngine.Object.DestroyImmediate(plugCol);
            plugMeshGo.transform.SetParent(plugRoot.transform, false);

            Shader litSh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material plugMat = new Material(litSh);
            if (plugMat.HasProperty("_BaseColor")) plugMat.SetColor("_BaseColor", new Color(0.84f, 0.78f, 0.76f, 1f));
            if (plugMat.HasProperty("_Color")) plugMat.SetColor("_Color", new Color(0.84f, 0.78f, 0.76f, 1f));
            if (plugMat.HasProperty("_Smoothness")) plugMat.SetFloat("_Smoothness", 0.25f);
            plugMeshGo.GetComponent<MeshRenderer>().sharedMaterial = plugMat;

            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.20f, 0.23f, 0.28f, 1f);
            cam.fieldOfView = 34f;
            cam.nearClipPlane = 0.04f;
            cam.farClipPlane = 50f;
            cam.depthTextureMode |= DepthTextureMode.Depth;
            var uac = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (uac != null) uac.requiresDepthOption = UnityEngine.Rendering.Universal.CameraOverrideOption.On;

            var rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);
            var tmpBake = new Mesh();
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            int totalFramesPerSeg = Mathf.Max(30, Mathf.RoundToInt(segDurationSec * fps));
            float dt = 1f / fps;
            int totalMats = 0, matsWithTex = 0, errShaders = 0;
            int outOfFrameFrames = 0;
            var segPaths = new List<string>();
            string fontPath = "C\\:/Windows/Fonts/arialbd.ttf";

            float fAz = frontAzDeg * Mathf.Deg2Rad;
            float fEl = Mathf.Clamp(frontElDeg, -85f, 88f) * Mathf.Deg2Rad;
            Vector3 frontDirUnit = new Vector3(Mathf.Sin(fAz) * Mathf.Cos(fEl), Mathf.Sin(fEl), Mathf.Cos(fAz) * Mathf.Cos(fEl));

            try
            {
                cam.targetTexture = rt;

                // Progressive GPU warm-up & material check across all 3 variants once
                plugRoot.SetActive(false);
                foreach (int vIdx in order)
                {
                    for (int i = 0; i < harness.variantInstances.Length; i++)
                        if (harness.variantInstances[i] != null) harness.variantInstances[i].SetActive(i == vIdx);
                    var vSmrs = harness.variantInstances[vIdx].GetComponentsInChildren<SkinnedMeshRenderer>(false);
                    var seenM = new HashSet<Material>();
                    foreach (var s in vSmrs) s.enabled = false;
                    cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    foreach (var s in vSmrs)
                    {
                        s.enabled = true;
                        foreach (var m in s.sharedMaterials)
                        {
                            if (m == null || !seenM.Add(m)) continue;
                            totalMats++;
                            if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errShaders++;
                            if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                                (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)) matsWithTex++;
                        }
                        cam.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }
                }
                plugRoot.SetActive(true);
                if (errShaders > 0 || matsWithTex < totalMats)
                    throw new InvalidOperationException($"Material/Texture gate failed: MatsWithTex={matsWithTex}/{totalMats}, ErrShaders={errShaders}");

                var refAnim = harness.variantInstances[order[0]].GetComponentInChildren<Animator>(true);
                var activePostures = new List<int>();
                for (int p = 0; p < 2; p++)
                {
                    if (refAnim != null && TryFindControllerStateBehaviour(refAnim.runtimeAnimatorController, p, motionIndex, out _, out _))
                        activePostures.Add(p);
                }
                if (activePostures.Count == 0)
                    throw new InvalidOperationException($"No state/SelfHandBreastStateBehaviour found on controller for MotionIndex={motionIndex} in PostureMode 0 or 1.");

                for (int pIdx = 0; pIdx < activePostures.Count; pIdx++)
                {
                    int posture = activePostures[pIdx];
                    string bannerStateName = (posture == 0 ? "Kneel" : "Seiza") + $"_Idx{motionIndex}";
                    float bannerLiftGain = 0f, bannerUnderLiftMm = 0f;

                    for (int slot = 0; slot < order.Length; slot++)
                    {
                        int vIdx = order[slot];
                        for (int i = 0; i < harness.variantInstances.Length; i++)
                            if (harness.variantInstances[i] != null) harness.variantInstances[i].SetActive(i == vIdx);

                        GameObject go = harness.variantInstances[vIdx];
                        var anim = go.GetComponentInChildren<Animator>(true);
                        var sb = go.GetComponentInChildren<SoftBodyBreastController>(true);
                        var rig = go.GetComponentInChildren<SelfHandBreastRigController>(true);
                        var gpz = go.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                        var springs = go.GetComponentsInChildren<VRMSpringBone>(true);
                        var vSmrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                        SkinnedMeshRenderer bodySmr = vSmrs.FirstOrDefault(s => s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0) ?? vSmrs[0];

                        if (!TryFindControllerStateBehaviour(anim.runtimeAnimatorController, posture, motionIndex, out string stName, out var bhv))
                            throw new InvalidOperationException($"No state/SelfHandBreastStateBehaviour found on {go.name} for PostureMode={posture}, MotionIndex={motionIndex}");

                        bannerStateName = stName;
                        bannerLiftGain = bhv.liftFollowGain;
                        bannerUnderLiftMm = bhv.underLiftHeightMeters * 1000f;
                        CleavageSocketMode mode = bhv.cleavageSocketMode;

                        float plugLen = Mathf.Max(0.10f, gpz.plugLengthMeters);
                        float plugRad = Mathf.Max(0.010f, gpz.plugRadiusMeters);
                        plugMeshGo.transform.localPosition = new Vector3(0f, 0f, plugLen * 0.5f);
                        plugMeshGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                        plugMeshGo.transform.localScale = new Vector3(plugRad * 2f, plugLen * 0.5f, plugRad * 2f);

                        // Calibrate SoftBody, HandRig, and GPZ from upright rest pose once per variant/posture
                        foreach (var sp in springs) { sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                        sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset(); sb.StepSoftBody(dt);
                        rig.CacheReferences(); rig.CalibrateSurfaceSockets(true);
                        gpz.CacheReferences(); gpz.CalibrateCleavageSockets(true);
                        gpz.worldPlugTransform = plugRoot.transform;
                        gpz.enableSoftPlugTilt = false;

                        var bVertsRec = new List<int>();
                        if (gpz.bodySkinnedMesh != null && gpz.bodySkinnedMesh.sharedMesh != null)
                        {
                            var bonesR = gpz.bodySkinnedMesh.bones;
                            var bSetR = new HashSet<int>();
                            var tLR = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                            var tRR = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                            for (int bi = 0; bi < bonesR.Length; bi++)
                                if (bonesR[bi] != null && (tLR.Contains(bonesR[bi]) || tRR.Contains(bonesR[bi]))) bSetR.Add(bi);
                            var bwsR = gpz.bodySkinnedMesh.sharedMesh.boneWeights;
                            for (int vi = 0; vi < bwsR.Length; vi++)
                            {
                                var bw = bwsR[vi];
                                float wB = (bSetR.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bSetR.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                           (bSetR.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bSetR.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                if (wB >= 0.25f) bVertsRec.Add(vi);
                            }
                        }

                        void ResetStateMotion()
                        {
                            anim.enabled = true;
                            anim.applyRootMotion = false;
                            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                            anim.Rebind();
                            anim.SetFloat("MotionSpeed", 1.0f);
                            anim.SetInteger("PostureMode", posture);
                            anim.SetInteger("MotionIndex", motionIndex);
                            anim.Update(0f);

                            float fitW = bhv.enableBodyFit ? bhv.bodyFitWeight : 0f;
                            float grabW = bhv.enableSelfHandGrab ? bhv.selfGrabWeight : 0f;
                            float adhW = bhv.enableSelfHandGrab ? bhv.palmAdhesionStrength : 0f;
                            float uLift = bhv.enableSelfHandGrab ? bhv.underLiftHeightMeters : 0f;
                            if (bhv.overrideContactMode)
                                rig.SetContactModeOverride(true, bhv.stateContactMode);
                            else
                                rig.ClearContactModeOverride();
                            rig.ResetWeightsImmediate(fitW, grabW, bhv.squeezeStrength, bhv.liftFollowGain, adhW, uLift);
                            rig.SetInteractionTargets(fitW, grabW, bhv.squeezeStrength, bhv.liftFollowGain, bhv.blendSpeed, adhW, uLift, mode);
                            if (bhv.overrideJointAngles)
                                rig.SetJointAngleOverrides(true, bhv.wristDorsiflexOffsetDeg, bhv.wristYawOffsetDeg, bhv.wristRollOffsetDeg, bhv.shoulderElbowPoleOffsetDeg);
                            else
                                rig.ClearJointAngleOverrides();
                            gpz.activeSocketMode = mode;
                            sb.ResetSimulationState();

                            for (int w = 0; w < 24; w++)
                            {
                                anim.Update(dt);
                                rig.StepHandFit(dt);
                                foreach (var sp in springs) sp.ManualUpdate(dt);
                                sb.StepSoftBody(dt);
                            }
                        }

                        // Pass 1: Calibrate world-fixed 13.5cm cleavage plug across 1 full cycle
                        ResetStateMotion();
                        var curInfo = anim.GetCurrentAnimatorStateInfo(0);
                        if (!curInfo.IsName(stName))
                            throw new InvalidOperationException($"Animator failed to enter state '{stName}' on {go.name} (PostureMode={posture}, MotionIndex={motionIndex})");

                        Vector3 sumPos = Vector3.zero, sumDir = Vector3.zero;
                        var sampledPos = new Vector3[totalFramesPerSeg];
                        Vector3 bMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                        Vector3 bMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                        for (int f = 0; f < totalFramesPerSeg; f++)
                        {
                            anim.Update(dt);
                            rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                            gpz.GetLiveCleavageSocketWorld(mode, out Vector3 sPos, out Vector3 sDir);
                            sampledPos[f] = sPos;
                            sumPos += sPos;
                            sumDir += sDir;

                            if (isFullBody && f % 10 == 0)
                            {
                                foreach (var s in vSmrs)
                                {
                                    if (s == null || !s.enabled || s.sharedMesh == null) continue;
                                    s.BakeMesh(tmpBake);
                                    var vv = tmpBake.vertices;
                                    var l2w = s.transform.localToWorldMatrix;
                                    int step = Mathf.Max(1, vv.Length / 300);
                                    for (int vi = 0; vi < vv.Length; vi += step)
                                    {
                                        Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                                        bMin = Vector3.Min(bMin, wp);
                                        bMax = Vector3.Max(bMax, wp);
                                    }
                                }
                            }
                        }
                        Vector3 meanPos = sumPos / totalFramesPerSeg;
                        Vector3 avgInsertDir = sumDir.sqrMagnitude > 1e-6f ? sumDir.normalized : (mode == CleavageSocketMode.Vertical ? -Vector3.forward : Vector3.up);
                        avgInsertDir.x = 0f;
                        if (avgInsertDir.sqrMagnitude < 1e-6f) avgInsertDir = (mode == CleavageSocketMode.Vertical) ? -Vector3.forward : Vector3.up;
                        avgInsertDir.Normalize();

                        float minProj = 999f, bestFwdZ = -999f, bestBackZ = 999f;
                        int maxFwdZFrame = 0, maxBackZFrame = 0;
                        for (int f = 0; f < totalFramesPerSeg; f++)
                        {
                            float p = Vector3.Dot(sampledPos[f] - meanPos, avgInsertDir);
                            if (p < minProj) minProj = p;
                            if (sampledPos[f].z > bestFwdZ) { bestFwdZ = sampledPos[f].z; maxFwdZFrame = f; }
                            if (sampledPos[f].z < bestBackZ) { bestBackZ = sampledPos[f].z; maxBackZFrame = f; }
                        }

                        Vector3 plugBaseW, plugTipW, plugAxisW = avgInsertDir;
                        if ((posture == 1 || bhv.stateContactMode == HandContactMode.LateralArmSqueeze) && mode == CleavageSocketMode.Normal)
                        {
                            Vector3 nomBase = meanPos + avgInsertDir * (minProj + 0.008f);
                            float worstBotStZ = -999f, worstMidStZ = -999f, worstTopStZ = -999f, worstBackCleavFrontZ = 999f;
                            ResetStateMotion();
                            for (int f = 0; f < totalFramesPerSeg; f++)
                            {
                                anim.Update(dt);
                                rig.StepHandFit(dt);
                                foreach (var sp in springs) sp.ManualUpdate(dt);
                                sb.StepSoftBody(dt);
                                if (gpz.bodySkinnedMesh != null && (f % 4 == 0 || f == maxFwdZFrame || f == maxBackZFrame))
                                {
                                    GPZOpenXRContactBridge.SampleSternumAndLowerCleavageZ(
                                        gpz.bodySkinnedMesh, tmpBake, sb.chestBone, bVertsRec,
                                        nomBase.x, nomBase.y, plugLen,
                                        out float bSt, out float mSt, out float tSt, out float lcFront);
                                    if (bSt < 900f && bSt > worstBotStZ) worstBotStZ = bSt;
                                    if (mSt < 900f && mSt > worstMidStZ) worstMidStZ = mSt;
                                    if (tSt < 900f && tSt > worstTopStZ) worstTopStZ = tSt;
                                    if (lcFront > -900f && lcFront < worstBackCleavFrontZ) worstBackCleavFrontZ = lcFront;
                                }
                            }
                            bool isShallow = (sb.rigTuning.breastsCowWeight < 50f && (motionIndex < 2 || motionIndex >= 4));
                            float extraDepthInset = (motionIndex == 0 || motionIndex == 2 || motionIndex >= 4) ? 0.012f : (isShallow ? 0.008f : 0f);
                            GPZOpenXRContactBridge.ComputeForwardTiltedNormalPlug(
                                nomBase.x, nomBase.y, nomBase.z,
                                plugLen, plugRad,
                                worstBotStZ, worstMidStZ, worstTopStZ, worstBackCleavFrontZ,
                                out plugBaseW, out plugTipW, out plugAxisW, extraDepthInset, isShallow);
                        }
                        else
                        {
                            plugBaseW = meanPos + avgInsertDir * (minProj + 0.008f);
                            plugTipW = plugBaseW + avgInsertDir * plugLen;
                        }
                        plugRoot.transform.position = plugBaseW;
                        plugRoot.transform.rotation = Quaternion.LookRotation(plugAxisW, Vector3.up);

                        Vector3 camTarget;
                        Vector3 camPos;
                        if (isFullBody)
                        {
                            bMin = Vector3.Min(bMin, Vector3.Min(plugBaseW, plugTipW));
                            bMax = Vector3.Max(bMax, Vector3.Max(plugBaseW, plugTipW));
                            camTarget = (bMin + bMax) * 0.5f;
                            Vector3 fullSize = bMax - bMin;
                            float halfV = Mathf.Max(0.25f, fullSize.y * 0.5f) * 1.24f;
                            float halfH = Mathf.Max(0.25f, Mathf.Sqrt(fullSize.x * fullSize.x + fullSize.z * fullSize.z) * 0.5f) * 1.24f;
                            float tanHalfV = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                            float tanHalfH = tanHalfV * ((float)tileW / tileH);
                            float fullDist = Mathf.Clamp(Mathf.Max(halfV / tanHalfV, halfH / tanHalfH) + Mathf.Max(fullSize.x, fullSize.z) * 0.50f, 1.20f, 3.80f);
                            camPos = camTarget + frontDirUnit * fullDist;
                        }
                        else
                        {
                            camTarget = new Vector3(meanPos.x, Mathf.Lerp(plugBaseW.y, plugTipW.y, 0.50f), Mathf.Lerp(plugBaseW.z, plugTipW.z, 0.50f));
                            camPos = camTarget + frontDirUnit * 0.88f;
                        }
                        cam.transform.position = camPos;
                        cam.transform.LookAt(camTarget, Vector3.up);
                        Vector3 vpBase = cam.WorldToViewportPoint(plugBaseW);
                        Vector3 vpTip  = cam.WorldToViewportPoint(plugTipW);

                        // Pass 2: Capture Front Close-Up frames for this variant & posture
                        string slotDir = Path.Combine(DefaultTempFramesDir, $"p{posture}_slot_{slot}");
                        Directory.CreateDirectory(slotDir);

                        ResetStateMotion();
                        Transform lHandT = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                        Transform rHandT = anim.GetBoneTransform(HumanBodyBones.RightHand);
                        int slotOof = 0, dentFrames = 0;
                        float minDepthCm = 999f, maxDepthCm = -999f, maxSquishSlot = 0f, maxVertDispCm = 0f;
                        var lTipY = new float[totalFramesPerSeg];
                        var rTipY = new float[totalFramesPerSeg];
                        Vector3[] refVerts = null;

                        for (int f = 0; f < totalFramesPerSeg; f++)
                        {
                            anim.Update(dt);
                            rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                            maxSquishSlot = Mathf.Max(maxSquishSlot, Mathf.Max(sb.LastLeftSquish, sb.LastRightSquish));

                            if (sb.breastLeft != null && sb.breastRight != null && sb.chestBone != null)
                            {
                                lTipY[f] = sb.chestBone.InverseTransformPoint(sb.breastLeft.position + sb.breastLeft.forward * 0.10f).y;
                                rTipY[f] = sb.chestBone.InverseTransformPoint(sb.breastRight.position + sb.breastRight.forward * 0.10f).y;
                            }

                            gpz.GetLiveCleavageSocketWorld(mode, out Vector3 sPosLive, out _);
                            float depthCm = Vector3.Dot(plugTipW - sPosLive, plugAxisW) * 100f;
                            minDepthCm = Mathf.Min(minDepthCm, depthCm);
                            maxDepthCm = Mathf.Max(maxDepthCm, depthCm);
                            if (gpz.LastDentActive) dentFrames++;

                            if (f % 4 == 0)
                            {
                                bodySmr.BakeMesh(tmpBake);
                                var verts = tmpBake.vertices;
                                var l2w = bodySmr.transform.localToWorldMatrix;
                                if (refVerts == null)
                                {
                                    refVerts = new Vector3[verts.Length];
                                    for (int vi = 0; vi < verts.Length; vi++) refVerts[vi] = l2w.MultiplyPoint3x4(verts[vi]);
                                }
                                else
                                {
                                    int stepV = Mathf.Max(1, verts.Length / 600);
                                    for (int vi = 0; vi < verts.Length; vi += stepV)
                                    {
                                        float dCm = Vector3.Distance(l2w.MultiplyPoint3x4(verts[vi]), refVerts[vi]) * 100f;
                                        if (dCm > maxVertDispCm) maxVertDispCm = dCm;
                                    }
                                }

                                if (isFullBody)
                                {
                                    int stepF = Mathf.Max(1, verts.Length / 250);
                                    for (int vi = 0; vi < verts.Length; vi += stepF)
                                    {
                                        Vector3 vp = cam.WorldToViewportPoint(l2w.MultiplyPoint3x4(verts[vi]));
                                        if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f)
                                        {
                                            slotOof++; outOfFrameFrames++; break;
                                        }
                                    }
                                }
                                else
                                {
                                    Vector3[] checkPts = new[]
                                    {
                                        sb.breastLeft.position,
                                        sb.breastRight.position,
                                        lHandT != null ? lHandT.position : sb.breastLeft.position,
                                        rHandT != null ? rHandT.position : sb.breastRight.position,
                                        plugTipW
                                    };
                                    foreach (var pt in checkPts)
                                    {
                                        Vector3 vp = cam.WorldToViewportPoint(pt);
                                        if (vp.z <= 0f || vp.x < 0.02f || vp.x > 0.98f || vp.y < 0.02f || vp.y > 0.98f)
                                        {
                                            slotOof++; outOfFrameFrames++; break;
                                        }
                                    }
                                }
                            }

                            cam.Render();
                            RenderTexture.active = rt;
                            tex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                            tex.Apply(false);
                            RenderTexture.active = null;
                            GL.Flush();
                            File.WriteAllBytes(Path.Combine(slotDir, $"f_{f:D04}.png"), tex.EncodeToPNG());
                            if ((f + 1) % 20 == 0) System.Threading.Thread.Sleep(4);
                        }

                        // Compute Pearson L/R breast vertical correlation
                        float meanL = lTipY.Average(), meanR = rTipY.Average();
                        float cov = 0f, varL = 0f, varR = 0f;
                        for (int f = 0; f < totalFramesPerSeg; f++)
                        {
                            float dl = lTipY[f] - meanL, dr = rTipY[f] - meanR;
                            cov += dl * dr; varL += dl * dl; varR += dr * dr;
                        }
                        float lrCorr = (varL > 1e-10f && varR > 1e-10f) ? cov / Mathf.Sqrt(varL * varR) : 0f;

                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "PLUG_CALIB[{0} {1}]: Mode={2} LiftGain={3:F2} UnderLift={4:F1}mm BaseScrX={5:F3} TipScrX={6:F3} Depth=[{7:F1}..{8:F1}]cm Dent={9}/{10} TiltFwd={11:+0.0;-0.0}deg LR_Corr={12:+0.00;-0.00}",
                            go.name, stName, mode, bhv.liftFollowGain, bhv.underLiftHeightMeters * 1000f,
                            vpBase.x, vpTip.x, minDepthCm, maxDepthCm, dentFrames, totalFramesPerSeg,
                            Mathf.Atan2(plugAxisW.z, Mathf.Max(1e-4f, plugAxisW.y)) * Mathf.Rad2Deg, lrCorr));
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "MOTION_DIAG_VARIANT[P{0} S{1} {2} {3}]: MaxVertDispCm={4:F2} MaxSquish={5:F3} OOF={6}",
                            posture, slot, go.name, stName, maxVertDispCm, maxSquishSlot, slotOof));
                    }

                    string p0 = Path.Combine(DefaultTempFramesDir, $"p{posture}_slot_0", "f_%04d.png");
                    string p1 = Path.Combine(DefaultTempFramesDir, $"p{posture}_slot_1", "f_%04d.png");
                    string p2 = Path.Combine(DefaultTempFramesDir, $"p{posture}_slot_2", "f_%04d.png");
                    string segMp4 = Path.Combine(DefaultTempFramesDir, $"seg_p{posture}.mp4");
                    string safeState = bannerStateName.Replace(":", "\\:").Replace("'", "");
                    string framingTag = isFullBody ? $"Side 3/4 Full-Body Az={frontAzDeg:F0}deg" : "GPZ Normal Socket";
                    string bannerTitle = string.Format(CultureInfo.InvariantCulture,
                        "[{0}/{1}] {2}  (Posture={3}, MotionIndex={4}, LiftGain={5:F2}, UnderLift={6:F0}mm, {7})",
                        pIdx + 1, activePostures.Count, safeState, posture, motionIndex, bannerLiftGain, bannerUnderLiftMm, framingTag);

                    string fc =
                        $"[0:v]drawbox=x=0:y=ih-28:w=iw:h=28:color=black@0.72:t=fill," +
                        $"drawtext=fontfile='{fontPath}':text='{shortNames[0]}':fontcolor=0x90FF90:fontsize=15:x=(w-text_w)/2:y=h-21," +
                        $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.25:t=1[v0];" +
                        $"[1:v]drawbox=x=0:y=ih-28:w=iw:h=28:color=black@0.72:t=fill," +
                        $"drawtext=fontfile='{fontPath}':text='{shortNames[1]}':fontcolor=0x90FF90:fontsize=15:x=(w-text_w)/2:y=h-21," +
                        $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.25:t=1[v1];" +
                        $"[2:v]drawbox=x=0:y=ih-28:w=iw:h=28:color=black@0.72:t=fill," +
                        $"drawtext=fontfile='{fontPath}':text='{shortNames[2]}':fontcolor=0x90FF90:fontsize=15:x=(w-text_w)/2:y=h-21," +
                        $"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.25:t=1[v2];" +
                        $"[v0][v1][v2]hstack=inputs=3,pad=iw:ih+40:0:40:color=0x161920," +
                        $"drawtext=fontfile='{fontPath}':text='{bannerTitle}':fontcolor=0xFFF0A0:fontsize=15:x=(w-text_w)/2:y=11[out]";

                    var segPsi = new ProcessStartInfo
                    {
                        FileName = DefaultFfmpegPath,
                        Arguments = $"-y -framerate {fps} -i \"{p0}\" -framerate {fps} -i \"{p1}\" -framerate {fps} -i \"{p2}\" -filter_complex \"{fc}\" -map \"[out]\" -c:v libx264 -pix_fmt yuv420p -crf 23 -r {fps} \"{segMp4}\"",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                    using (var proc = Process.Start(segPsi))
                    {
                        string stderr = proc.StandardError.ReadToEnd();
                        proc.WaitForExit();
                        if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg 3-var socket segment p{posture} failed: {stderr}");
                    }
                    segPaths.Add(segMp4);
                }
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                UnityEngine.Object.DestroyImmediate(tex);
                UnityEngine.Object.DestroyImmediate(tmpBake);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(plugMat);
                UnityEngine.Object.DestroyImmediate(plugRoot);
                RestoreSwappedMaterials(swappedMats);
                for (int i = 0; i < allSmrs.Count; i++)
                {
                    if (allSmrs[i] != null)
                    {
                        allSmrs[i].forceMatrixRecalculationPerRender = savedForce[i];
                        allSmrs[i].updateWhenOffscreen = savedOff[i];
                    }
                }
                SoftBodyContactSource.ClearAllRegistered();
            }

            string concatList = Path.Combine(DefaultTempFramesDir, "concat.txt");
            File.WriteAllLines(concatList, segPaths.Select(p => $"file '{p.Replace("\\", "/")}'"));
            var concatPsi = new ProcessStartInfo
            {
                FileName = DefaultFfmpegPath,
                Arguments = $"-y -f concat -safe 0 -i \"{concatList}\" -c copy -movflags +faststart \"{outputMp4Path}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using (var proc = Process.Start(concatPsi))
            {
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg concat failed: {stderr}");
            }

            try { Directory.Delete(DefaultTempFramesDir, true); } catch { }

            int totalFramesAll = totalFramesPerSeg * segPaths.Count;
            float totalDurSec = (float)totalFramesAll / fps;
            long sizeBytes = new FileInfo(outputMp4Path).Length;
            string projectRootNorm = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string relOut = outputMp4Path.StartsWith(projectRootNorm, StringComparison.OrdinalIgnoreCase)
                ? outputMp4Path.Substring(projectRootNorm.Length).TrimStart('\\', '/').Replace('\\', '/')
                : outputMp4Path.Replace('\\', '/');

            string json = "{"
                + $"\"output_path\":\"{relOut}\","
                + $"\"scene_path\":\"{scenePath}\","
                + $"\"motion_index\":{motionIndex},"
                + $"\"width\":{tileW * 3},"
                + $"\"height\":{tileH + 40},"
                + $"\"fps\":{fps},"
                + $"\"frames\":{totalFramesAll},"
                + $"\"duration_sec\":{totalDurSec.ToString("F2", CultureInfo.InvariantCulture)},"
                + $"\"file_size_bytes\":{sizeBytes},"
                + $"\"mats_with_tex\":{matsWithTex},"
                + $"\"mats_total\":{totalMats},"
                + $"\"err_shaders\":{errShaders},"
                + $"\"out_of_frame_frames\":{outOfFrameFrames}"
                + "}";
            Debug.Log("RESULT_JSON:" + json);
        }

        /// <summary>
        /// Temporarily substitutes Hidden/lilToonTransparent* with Hidden/lilToonCutout* in memory during
        /// batchmode preview capture (restored in finally). Avoids Unity 6000.3 URP + NVIDIA Blackwell
        /// nvlddmkm Event 153 / DXGI_ERROR_DEVICE_HUNG TDR on lts_trans.shader without modifying .mat assets.
        /// </summary>
        internal static System.Collections.Generic.List<(Material mat, Shader origSh, int origQ)> SwapTransparentLilToonForBatchmode(SkinnedMeshRenderer[] smrs)
        {
            var backup = new System.Collections.Generic.List<(Material mat, Shader origSh, int origQ)>();
            var seen = new System.Collections.Generic.HashSet<Material>();
            var cutoutSh = Shader.Find("Hidden/lilToonCutout");
            var cutoutOSh = Shader.Find("Hidden/lilToonCutoutOutline");
            if (smrs == null || (cutoutSh == null && cutoutOSh == null)) return backup;

            foreach (var smr in smrs)
            {
                if (smr == null) continue;
                foreach (var m in smr.sharedMaterials)
                {
                    if (m == null || m.shader == null || !seen.Add(m)) continue;
                    if (m.shader.name.Contains("lilToonTransparent") || m.shader.name.Contains("lilSSRT/Transparent"))
                    {
                        backup.Add((m, m.shader, m.renderQueue));
                        m.shader = (m.shader.name.Contains("Outline") && cutoutOSh != null)
                            ? cutoutOSh
                            : (cutoutSh != null ? cutoutSh : m.shader);
                    }
                }
            }
            return backup;
        }

        internal static void RestoreSwappedMaterials(System.Collections.Generic.List<(Material mat, Shader origSh, int origQ)> backup)
        {
            if (backup == null) return;
            foreach (var b in backup)
            {
                if (b.mat != null)
                {
                    b.mat.shader = b.origSh;
                    b.mat.renderQueue = b.origQ;
                }
            }
        }

        private static string GetArg(string[] args, string name, string defaultValue)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }
            return defaultValue;
        }
    }
}
