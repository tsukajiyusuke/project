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
