using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace VRProject.Playable
{
    /// <summary>
    /// Lightweight Android/Quest 3 startup telemetry writer (no-op in Editor and PC builds).
    /// Persists key boot/frame milestones to Application.persistentDataPath/q3_boot.log so
    /// Quest 3 logcat ring-buffer rollover never hides early startup diagnostics, then destroys
    /// itself immediately after reaching 60 steady frames (zero ongoing runtime Update overhead).
    /// In DEVELOPMENT_BUILD only, when optional marker file persistentDataPath/enable_bisect.txt
    /// exists, progressively enables render stages (6 frames each) to pinpoint any Adreno GPU hang.
    /// </summary>
    [DefaultExecutionOrder(20000)]
    public sealed class Quest3BootDiagnostics : MonoBehaviour
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        private static string s_logPath;
        private static float s_bootRealtime;

        private int _frameCount;
        private float _lastFrameRealtime;
        private bool _loggedSteady;

#if DEVELOPMENT_BUILD
        // Opt-in GPU hang bisector state (DEVELOPMENT_BUILD only, active when enable_bisect.txt exists on device)
        private bool _bisectActive;
        private int _bisectStage = -1;
        private int _bisectStageFrames;
        private bool _bisectDetectedHang;
        private readonly List<Renderer> _allEnabledRenderers = new List<Renderer>();
        private readonly List<int> _rendererStage = new List<int>();
        private readonly List<Light> _shadowLights = new List<Light>();
        private readonly List<LightShadows> _shadowLightModes = new List<LightShadows>();
        private UniversalAdditionalCameraData _mainUrpCam;
        private CameraOverrideOption _origColorOpt;
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void OnBeforeSceneLoad()
        {
            try
            {
                s_bootRealtime = Time.realtimeSinceStartup;
                s_logPath = Path.Combine(Application.persistentDataPath, "q3_boot.log");
                File.WriteAllText(s_logPath,
                    $"=== Q3_BOOT start={DateTime.UtcNow:O} unity={Application.unityVersion} " +
                    $"gpu='{SystemInfo.graphicsDeviceName}' api={SystemInfo.graphicsDeviceType} " +
                    $"ver='{SystemInfo.graphicsDeviceVersion}' mt={SystemInfo.graphicsMultiThreaded} " +
                    $"vramMB={SystemInfo.graphicsMemorySize} ramMB={SystemInfo.systemMemorySize} ===\n");
                AppendLine($"BeforeSceneLoad quality={QualitySettings.GetQualityLevel()}({QualitySettings.names[QualitySettings.GetQualityLevel()]})");
            }
            catch { }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void OnAfterSceneLoad()
        {
            try
            {
                var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                Camera cam = Camera.main;
                AppendLine(
                    $"AfterSceneLoad scene='{SceneManager.GetActiveScene().name}' " +
                    $"urp='{(rp != null ? rp.name : "null")}' scale={(rp != null ? rp.renderScale : -1f):F2} " +
                    $"msaa={(rp != null ? rp.msaaSampleCount : -1)} depth={(rp != null && rp.supportsCameraDepthTexture)} " +
                    $"opaque={(rp != null && rp.supportsCameraOpaqueTexture)} cam='{(cam != null ? cam.name : "null")}' " +
                    $"camHdr={(cam != null && cam.allowHDR)} camMsaa={(cam != null && cam.allowMSAA)}");

                var go = new GameObject("Quest3BootDiagnostics");
                DontDestroyOnLoad(go);
                go.AddComponent<Quest3BootDiagnostics>();
            }
            catch { }
        }

        private void Awake()
        {
            _lastFrameRealtime = Time.realtimeSinceStartup;
#if DEVELOPMENT_BUILD
            try
            {
                string marker = Path.Combine(Application.persistentDataPath, "enable_bisect.txt");
                if (File.Exists(marker))
                {
                    InitBisector();
                }
            }
            catch (Exception ex)
            {
                AppendLine($"BisectInitErr: {ex.Message}");
            }
#endif
        }

#if DEVELOPMENT_BUILD
        private void InitBisector()
        {
            _bisectActive = true;
            _allEnabledRenderers.Clear();
            _rendererStage.Clear();
            _shadowLights.Clear();
            _shadowLightModes.Clear();

            Camera cam = Camera.main;
            if (cam != null)
            {
                _mainUrpCam = cam.GetComponent<UniversalAdditionalCameraData>();
                if (_mainUrpCam != null)
                {
                    _origColorOpt = _mainUrpCam.requiresColorOption;
                    _mainUrpCam.requiresColorOption = CameraOverrideOption.Off;
                }
            }

            foreach (Light l in FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (l != null && l.enabled && l.shadows != LightShadows.None)
                {
                    _shadowLights.Add(l);
                    _shadowLightModes.Add(l.shadows);
                    l.shadows = LightShadows.None;
                }
            }

            int c2 = 0, c3 = 0, c4 = 0, c5 = 0;
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (r == null || !r.enabled) continue;
                int stage = ClassifyRendererStage(r);
                _allEnabledRenderers.Add(r);
                _rendererStage.Add(stage);
                r.enabled = false;
                if (stage == 2) c2++;
                else if (stage == 3) c3++;
                else if (stage == 4) c4++;
                else if (stage == 5) c5++;
            }

            _bisectStage = 0;
            _bisectStageFrames = 0;
            AppendLine($"BISECT_START totalRenderers={_allEnabledRenderers.Count} (S2_base={c2}, S3_mosaic={c3}, S4_lilSSRT={c4}, S5_GPZ={c5}) shadowLights={_shadowLights.Count}");
            ApplyBisectStage(0);
        }

        private static int ClassifyRendererStage(Renderer r)
        {
            Material[] mats = r.sharedMaterials;
            int maxStage = 2;
            if (mats != null)
            {
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null || m.shader == null) continue;
                    string sn = m.shader.name ?? string.Empty;
                    if (sn.IndexOf("GPZ_lilSSRT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        sn.IndexOf("GPZ/", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        maxStage = Math.Max(maxStage, 5);
                    }
                    else if (sn.IndexOf("lilSSRT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             sn.IndexOf("lilToon", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        maxStage = Math.Max(maxStage, 4);
                    }
                    else if (sn.IndexOf("PlugMosaicOverlay", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        maxStage = Math.Max(maxStage, 3);
                    }
                }
            }
            return maxStage;
        }

        private void ApplyBisectStage(int stage)
        {
            _bisectStage = stage;
            _bisectStageFrames = 0;

            if (stage >= 1)
            {
                for (int i = 0; i < _shadowLights.Count; i++)
                {
                    if (_shadowLights[i] != null)
                        _shadowLights[i].shadows = _shadowLightModes[i];
                }
            }

            if (stage >= 3 && _mainUrpCam != null)
                _mainUrpCam.requiresColorOption = _origColorOpt;

            int enabledNow = 0;
            for (int i = 0; i < _allEnabledRenderers.Count; i++)
            {
                Renderer r = _allEnabledRenderers[i];
                if (r == null) continue;
                bool on = _rendererStage[i] <= stage;
                r.enabled = on;
                if (on) enabledNow++;
            }

            string label = stage switch
            {
                0 => "S0_EMPTY_CLEAR_ONLY",
                1 => "S1_SHADOWS_ON",
                2 => "S2_BASE_ROOM_UI_PARTNER",
                3 => "S3_OPAQUETEX_MOSAIC",
                4 => "S4_LILSSRT_FACE_HAIR_OUTFIT",
                5 => "S5_GPZ_BODY",
                _ => "S6_ALL_COMPLETE"
            };
            AppendLine($"BISECT_ENTER stage={stage}({label}) enabledRenderers={enabledNow}/{_allEnabledRenderers.Count}");
        }
#endif

        private void Update()
        {
            _frameCount++;
            float now = Time.realtimeSinceStartup;
            float dt = now - _lastFrameRealtime;
            _lastFrameRealtime = now;

#if DEVELOPMENT_BUILD
            if (_bisectActive)
            {
                _bisectStageFrames++;
                AppendLine($"BISECT_FRAME frame={_frameCount} stage={_bisectStage} sFrame={_bisectStageFrames} dt={dt * 1000f:F1}ms");

                if (!_bisectDetectedHang && _frameCount >= 2 && dt >= 3.0f)
                {
                    _bisectDetectedHang = true;
                    AppendLine($"BISECT_HANG_DETECTED at frame={_frameCount} stage={_bisectStage} sFrame={_bisectStageFrames} dt={dt * 1000f:F1}ms (Note: Vulkan swapchain lags by 1-2 frames!)");
                    return;
                }

                if (!_bisectDetectedHang && _bisectStage < 6 && _bisectStageFrames >= 6)
                {
                    ApplyBisectStage(_bisectStage + 1);
                }
                return;
            }
#endif

            if (_frameCount <= 5 || _frameCount == 10 || _frameCount == 30 || _frameCount == 60 || dt >= 1.5f)
            {
                var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                AppendLine(
                    $"Frame#{_frameCount} t={now - s_bootRealtime:F2}s dt={dt * 1000f:F1}ms " +
                    $"urp='{(rp != null ? rp.name : "null")}' msaa={(rp != null ? rp.msaaSampleCount : -1)} " +
                    $"fps={(dt > 1e-4f ? 1f / dt : 0f):F1}");
                if (_frameCount >= 60 && !_loggedSteady)
                {
                    _loggedSteady = true;
                    AppendLine("STEADY_60_FRAMES_REACHED");
                    enabled = false;
                    Destroy(gameObject);
                }
            }
        }

#if DEVELOPMENT_BUILD
        private void LateUpdate()
        {
            if (!_bisectActive || _bisectStage >= 6)
                return;

            // Keep late-initialized lights/camera overrides/renderers locked to the active bisect stage
            if (_bisectStage < 1)
            {
                for (int i = 0; i < _shadowLights.Count; i++)
                    if (_shadowLights[i] != null) _shadowLights[i].shadows = LightShadows.None;
            }
            if (_bisectStage < 3 && _mainUrpCam != null)
                _mainUrpCam.requiresColorOption = CameraOverrideOption.Off;
            for (int i = 0; i < _allEnabledRenderers.Count; i++)
            {
                Renderer r = _allEnabledRenderers[i];
                if (r != null) r.enabled = (_rendererStage[i] <= _bisectStage);
            }
        }
#endif

        private static void AppendLine(string msg)
        {
            string line = $"[Q3_BOOT +{Time.realtimeSinceStartup - s_bootRealtime:F2}s] {msg}";
            Debug.Log(line);
            try
            {
                if (!string.IsNullOrEmpty(s_logPath))
                    File.AppendAllText(s_logPath, line + "\n");
            }
            catch { }
        }
#endif
    }
}
