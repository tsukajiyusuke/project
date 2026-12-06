using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager.UI;
using UnityEditor.SceneManagement;
using UnityEngine;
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
        /// Temporarily substitutes Hidden/lilToonTransparent* with Hidden/lilToonCutout* in memory during
        /// batchmode preview capture (restored in finally). Avoids Unity 6000.3 URP + NVIDIA Blackwell
        /// nvlddmkm Event 153 / DXGI_ERROR_DEVICE_HUNG TDR on lts_trans.shader without modifying .mat assets.
        /// </summary>
        private static System.Collections.Generic.List<(Material mat, Shader origSh, int origQ)> SwapTransparentLilToonForBatchmode(SkinnedMeshRenderer[] smrs)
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
                    if (m.shader.name.Contains("lilToonTransparent"))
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

        private static void RestoreSwappedMaterials(System.Collections.Generic.List<(Material mat, Shader origSh, int origQ)> backup)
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
