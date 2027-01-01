using System;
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
    /// Quest 3 logcat ring-buffer rollover never hides early startup diagnostics.
    /// </summary>
    public sealed class Quest3BootDiagnostics : MonoBehaviour
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        private static string s_logPath;
        private static float s_bootRealtime;
        private int _frameCount;
        private float _lastFrameRealtime;
        private bool _loggedSteady;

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
        }

        private void Update()
        {
            _frameCount++;
            float now = Time.realtimeSinceStartup;
            float dt = now - _lastFrameRealtime;
            _lastFrameRealtime = now;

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
                }
            }
        }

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
