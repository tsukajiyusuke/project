#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using VRGame.SoftBody;
using VRGame.UI;
using VRProject.MfpBridge;
using VRProject.Playable;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        public const string UrpConfigFolder = "Assets/Settings/Project Configuration";
        public const string QualityLowUrpAssetPath = UrpConfigFolder + "/Quality Low URP Config.asset";
        public const string QualityMediumUrpAssetPath = UrpConfigFolder + "/Quality Medium URP Config.asset";
        public const string QualityHighUrpAssetPath = UrpConfigFolder + "/Quality High URP Config.asset";
        public const string QualityUltraUrpAssetPath = UrpConfigFolder + "/Quality URP Config.asset";
        public const string StandaloneRendererPresetPath = UrpConfigFolder + "/Standalone Preset.asset";
        public const string AndroidRendererPresetPath = UrpConfigFolder + "/Android Preset.asset";
        public const string RealisticVolumeProfileAssetPath = "Assets/Settings/MilltinaRealisticVolumeProfile.asset";
        public const string OpenXrPackageSettingsAssetPath = "Assets/XR/Settings/OpenXRPackageSettings.asset";

        private struct UrpTierSpec
        {
            public string assetPath;
            public string rendererPresetPath;
            public float renderScale;
            public int msaa;
            public bool supportsHdr;
            public ColorGradingMode colorGradingMode;
            public int colorGradingLutSize;
            public bool requireDepthTexture;
            public bool requireOpaqueTexture;
            public Downsampling opaqueDownsampling;
            public bool mainLightShadowsSupported;
            public int mainLightShadowResolution;
            public float shadowDistance;
            public int shadowCascadeCount;
            public bool softShadowsSupported;
            public int softShadowQualityInt; // URP serialized: 0=Low, 1=Medium, 2=High
            public int additionalLightsModeInt; // 0=Disabled, 1=PerPixel, 2=PerVertex
            public int additionalLightsLimit;
            public bool reflectionProbeBlending;
            public bool reflectionProbeBoxProjection;
            public bool prefilterSoftShadowsLow;
            public bool prefilterSoftShadowsMed;
            public bool prefilterSoftShadowsHigh;
        }

        private static readonly UrpTierSpec LowUrpSpec = new UrpTierSpec
        {
            assetPath = QualityLowUrpAssetPath,
            rendererPresetPath = AndroidRendererPresetPath, // NativeRenderPass=0 for Quest 3 Vulkan stability with OpaqueTexture
            renderScale = 1.00f, // Native 1:1 resolution eliminates upscaling pixelation & edge jaggies on Quest 3 & PC Low
            msaa = 4, // 4x hardware GMEM tile MSAA (Meta Quest 3 URP recommended; eliminates polygon/hair/eyelash jaggies)
            supportsHdr = false,
            colorGradingMode = ColorGradingMode.LowDynamicRange,
            colorGradingLutSize = 16,
            requireDepthTexture = false,
            requireOpaqueTexture = true, // Required for VRGame/URP/PlugMosaicOverlay
            opaqueDownsampling = Downsampling._4xBox,
            mainLightShadowsSupported = true,
            mainLightShadowResolution = 1024,
            shadowDistance = 4.5f,
            shadowCascadeCount = 1,
            softShadowsSupported = true,
            softShadowQualityInt = 0, // Low PCF (cheapest soft shadow filter; removes blocky shadow jaggies)
            additionalLightsModeInt = (int)LightRenderingMode.Disabled,
            additionalLightsLimit = 0,
            reflectionProbeBlending = false,
            reflectionProbeBoxProjection = true,
            prefilterSoftShadowsLow = true,
            prefilterSoftShadowsMed = false,
            prefilterSoftShadowsHigh = false
        };

        private static readonly UrpTierSpec MediumUrpSpec = new UrpTierSpec
        {
            assetPath = QualityMediumUrpAssetPath,
            rendererPresetPath = StandaloneRendererPresetPath,
            renderScale = 1.00f,
            msaa = 4,
            supportsHdr = true,
            colorGradingMode = ColorGradingMode.HighDynamicRange,
            colorGradingLutSize = 32,
            requireDepthTexture = true,
            requireOpaqueTexture = true,
            opaqueDownsampling = Downsampling._2xBilinear,
            mainLightShadowsSupported = true,
            mainLightShadowResolution = 1024,
            shadowDistance = 6.0f,
            shadowCascadeCount = 1,
            softShadowsSupported = true,
            softShadowQualityInt = 0, // Low PCF
            additionalLightsModeInt = (int)LightRenderingMode.PerPixel,
            additionalLightsLimit = 2,
            reflectionProbeBlending = true,
            reflectionProbeBoxProjection = true,
            prefilterSoftShadowsLow = true,
            prefilterSoftShadowsMed = true,
            prefilterSoftShadowsHigh = false
        };

        private static readonly UrpTierSpec HighUrpSpec = new UrpTierSpec
        {
            assetPath = QualityHighUrpAssetPath,
            rendererPresetPath = StandaloneRendererPresetPath,
            renderScale = 1.00f,
            msaa = 4,
            supportsHdr = true,
            colorGradingMode = ColorGradingMode.HighDynamicRange,
            colorGradingLutSize = 32,
            requireDepthTexture = true,
            requireOpaqueTexture = true,
            opaqueDownsampling = Downsampling._2xBilinear,
            mainLightShadowsSupported = true,
            mainLightShadowResolution = 2048,
            shadowDistance = 8.0f,
            shadowCascadeCount = 1,
            softShadowsSupported = true,
            softShadowQualityInt = 1, // Medium PCF
            additionalLightsModeInt = (int)LightRenderingMode.PerPixel,
            additionalLightsLimit = 4,
            reflectionProbeBlending = true,
            reflectionProbeBoxProjection = true,
            prefilterSoftShadowsLow = false,
            prefilterSoftShadowsMed = true,
            prefilterSoftShadowsHigh = true
        };

        [MenuItem("Tools/VR Pipeline/Setup & Verify 4-Tier Graphics Quality (Quest 3 Low Lock)")]
        public static void SetupAndVerifyGraphicsQualityInteractive()
        {
            SetupAndVerifyGraphicsQualityBatch();
        }

        /// <summary>
        /// Idempotently creates/configures 4-tier URP assets (preserving Quality URP Config.asset untouched as 最高),
        /// wires ProjectSettings/QualitySettings.asset (all tiers locked to 4-bone skinning, Android default=Low),
        /// enables Android OpenXR Foveated Rendering for Quest 3, and runs strict headless verification in
        /// MilltinaPlayableScene.unity covering all 4 PC tiers + Quest 3 locked-low &amp; hidden Quality row layout.
        /// Supports -diagnoseOnly true.
        /// </summary>
        public static void SetupAndVerifyGraphicsQualityBatch()
        {
            bool diagnoseOnly = string.Equals(GetArg("-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
            var errors = new List<string>();

            int origQualityLevel = QualitySettings.GetQualityLevel();

            if (!diagnoseOnly)
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                var ultraUrp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(QualityUltraUrpAssetPath);
                if (ultraUrp == null)
                {
                    errors.Add($"Missing baseline ultra URP asset '{QualityUltraUrpAssetPath}'");
                }
                else
                {
                    var lowUrp = EnsureConfiguredUrpAsset(LowUrpSpec, errors);
                    var medUrp = EnsureConfiguredUrpAsset(MediumUrpSpec, errors);
                    var highUrp = EnsureConfiguredUrpAsset(HighUrpSpec, errors);

                    if (lowUrp != null && medUrp != null && highUrp != null)
                        ConfigureProjectQualitySettingsAsset(lowUrp, medUrp, highUrp, ultraUrp, errors);
                }

                ConfigureAndroidOpenXrFoveatedRendering(errors);

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }

            // 1) Verify all 4 URP assets + Ultra baseline preservation
            bool urpAssetsOk = VerifyAllUrpTierAssets(errors);

            // 2) Verify ProjectSettings/QualitySettings.asset (4-bone skinning, pipeline links, Android default=Low)
            bool qualitySettingsAssetOk = VerifyProjectQualitySettingsAsset(errors);

            // 3) Verify Android OpenXR Foveated Rendering config
            bool openXrFoveationOk = VerifyAndroidOpenXrFoveatedRendering(errors);

            // 4) Runtime verification in MilltinaPlayableScene.unity (4 PC tiers + Quest 3 lock + UI collapse + non-destructive VolumeProfile)
            bool pcRuntimeTiersOk = false;
            bool questLockAndUiCollapseOk = false;
            bool volumeAssetUntouchedOk = false;

            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                errors.Add("Failed to open Assets/Scenes/MilltinaPlayableScene.unity");
            }
            else
            {
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var advCtrl = menuCtrl != null ? menuCtrl.AdvancedSettings : UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
                var milltina = menuCtrl != null && menuCtrl.TargetAnimator != null ? menuCtrl.TargetAnimator.gameObject : GameObject.Find("Milltina");
                var mainCam = Camera.main;
                var urpCam = mainCam != null ? mainCam.GetComponent<UniversalAdditionalCameraData>() : null;
                var bounceRig = UnityEngine.Object.FindFirstObjectByType<LilSSRTBounceCameraRig>(FindObjectsInactive.Include);
                Light keyLight = null;
                foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (l != null && string.Equals(l.gameObject.name, "StudioKeyLight", StringComparison.Ordinal))
                    {
                        keyLight = l;
                        break;
                    }
                }
                Volume globalVol = null;
                foreach (var v in UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (v != null && string.Equals(v.gameObject.name, "RealisticGlobalVolume", StringComparison.Ordinal))
                    {
                        globalVol = v;
                        break;
                    }
                }

                var diskVolProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(RealisticVolumeProfileAssetPath);
                bool origDiskBloomActive = false;
                BloomDownscaleMode origDiskBloomDownscale = BloomDownscaleMode.Half;
                int origDiskBloomMax = -1;
                if (diskVolProfile != null && diskVolProfile.TryGet<Bloom>(out var diskBloomInit))
                {
                    origDiskBloomActive = diskBloomInit.active;
                    origDiskBloomDownscale = diskBloomInit.downscale.value;
                    origDiskBloomMax = diskBloomInit.maxIterations.value;
                }

                bool origCamHdr = mainCam != null && mainCam.allowHDR;
                bool origCamPost = urpCam != null && urpCam.renderPostProcessing;
                CameraOverrideOption origCamDepth = urpCam != null ? urpCam.requiresDepthOption : CameraOverrideOption.UsePipelineSettings;
                LightShadows origKeyShadows = keyLight != null ? keyLight.shadows : LightShadows.Soft;

                if (menuCtrl == null || advCtrl == null || milltina == null || mainCam == null || urpCam == null)
                {
                    errors.Add("Missing SettingsMenuController / AdvancedSettingsController / Milltina / MainCamera in playable scene");
                }
                else
                {
                    string tmpSave = Path.Combine(Path.GetTempPath(), $"milltina_gfx_quality_verify_{Guid.NewGuid():N}.json");
                    try
                    {
                        advCtrl.SetAllowUnityQualityLevelSwitchInEditModeForTesting(true);
                        advCtrl.SetQuestQualityLockOverrideForTesting(false);
                        advCtrl.BindSceneCharacter(milltina);
                        advCtrl.InitializeState();
                        advCtrl.SetCustomSaveFilePathForTesting(tmpSave, () => new DateTime(2027, 1, 1, 20, 0, 0));
                        menuCtrl.SelectTab(3);
                        Canvas.ForceUpdateCanvases();

                        // Capture PC layout reference before Quest lock test
                        bool pcQualityRowVisible = advCtrl.IsQualitySectionVisible;
                        bool pcDeviceRowVisible = advCtrl.IsDeviceSectionVisible && !advCtrl.IsDeviceSyncOmitted;
                        float pcQualityY = advCtrl.QualitySectionRect != null ? advCtrl.QualitySectionRect.anchoredPosition.y : 0f;
                        float pcDeviceY = advCtrl.DeviceSectionRect != null ? advCtrl.DeviceSectionRect.anchoredPosition.y : 0f;
                        float pcLangY = advCtrl.LanguageSectionRect != null ? advCtrl.LanguageSectionRect.anchoredPosition.y : 0f;
                        float pcResetY = advCtrl.ResetButtonRect != null ? advCtrl.ResetButtonRect.anchoredPosition.y : 0f;
                        float pcContentH = advCtrl.ScrollContentRect != null ? advCtrl.ScrollContentRect.sizeDelta.y : 0f;
                        bool pcDefaultMedOk = advCtrl.ShaderQualityIndex == 1 && !advCtrl.IsQualityLockedToLow;

                        // Test all 4 PC tiers (0=低, 1=中, 2=高, 3=最高)
                        string[] expectedUrpNames = { "Quality Low URP Config", "Quality Medium URP Config", "Quality High URP Config", "Quality URP Config" };
                        float[] expectedScales = { 1.00f, 1.00f, 1.00f, 1.00f };
                        int[] expectedMsaa = { 4, 4, 4, 8 };
                        int[] expectedMipLimit = { 0, 0, 0, 0 };
                        bool[] expectedHdr = { false, true, true, true };
                        bool[] expectedPost = { false, true, true, true };
                        bool[] expectedBloom = { false, false, true, true };
                        int[] expectedBloomMaxIter = { 3, 4, 4, 6 };
                        bool[] expectedDepth = { false, true, true, true };
                        float[] expectedSsrtOff = { 1f, 0f, 0f, 0f };
                        LightShadows[] expectedShadows = { LightShadows.Soft, LightShadows.Soft, LightShadows.Soft, LightShadows.Soft };
                        float[] expectedFov = { 0.00f, 0.50f, 0.25f, 0.00f };

                        bool allFourTiersOk = pcDefaultMedOk && pcQualityRowVisible && pcDeviceRowVisible;
                        for (int q = 0; q < 4; q++)
                        {
                            advCtrl.SetShaderQualityIndex(q);
                            var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                            bool urpMatch = rp != null && string.Equals(rp.name, expectedUrpNames[q], StringComparison.Ordinal);
                            bool scaleMatch = rp != null && Mathf.Abs(rp.renderScale - expectedScales[q]) < 1e-3f;
                            bool msaaMatch = rp != null && rp.msaaSampleCount == expectedMsaa[q];
                            bool depthMatch = rp != null && rp.supportsCameraDepthTexture == expectedDepth[q];
                            bool opaqueMatch = rp != null && rp.supportsCameraOpaqueTexture;
                            bool mipMatch = QualitySettings.globalTextureMipmapLimit == expectedMipLimit[q];
                            bool skin4Match = QualitySettings.skinWeights == SkinWeights.FourBones;
                            bool camMatch = mainCam.allowHDR == expectedHdr[q] && urpCam.renderPostProcessing == expectedPost[q];
                            bool lightMatch = keyLight == null || keyLight.shadows == expectedShadows[q];
                            bool ssrtMatch = Mathf.Abs(advCtrl.LastAppliedSsrtMenuOff - expectedSsrtOff[q]) < 1e-3f &&
                                             Mathf.Abs(advCtrl.LastAppliedMenuQualityValue - (q + 1f)) < 1e-3f;
                            bool bounceMatch = bounceRig == null || (q == 0 ? !bounceRig.enabled : bounceRig.enabled);
                            bool bloomLiveMatch = advCtrl.LastAppliedBloomEnabled == expectedBloom[q] &&
                                                  advCtrl.LastAppliedBloomMaxIterations == expectedBloomMaxIter[q];
                            if (globalVol != null && globalVol.sharedProfile != null && globalVol.sharedProfile.TryGet<Bloom>(out var liveBloom))
                            {
                                if (liveBloom.active != expectedBloom[q] || liveBloom.maxIterations.value != expectedBloomMaxIter[q])
                                    bloomLiveMatch = false;
                            }
                            bool fovMatch = Mathf.Abs(advCtrl.LastAppliedFoveatedRenderingLevel - expectedFov[q]) < 1e-3f;

                            bool tierOk = urpMatch && scaleMatch && msaaMatch && depthMatch && opaqueMatch && mipMatch &&
                                          skin4Match && camMatch && lightMatch && ssrtMatch && bounceMatch && bloomLiveMatch && fovMatch;
                            Debug.Log(
                                $"GRAPHICS_QUALITY_TIER[{q}]: ok={tierOk} urp={(rp != null ? rp.name : "null")} scale={(rp != null ? rp.renderScale : -1f):F2} " +
                                $"msaa={(rp != null ? rp.msaaSampleCount : -1)} depth={(rp != null && rp.supportsCameraDepthTexture)} opaque={(rp != null && rp.supportsCameraOpaqueTexture)} " +
                                $"mipLimit={QualitySettings.globalTextureMipmapLimit} skin={QualitySettings.skinWeights} hdr={mainCam.allowHDR} post={urpCam.renderPostProcessing} " +
                                $"bloom={advCtrl.LastAppliedBloomEnabled}(maxIter={advCtrl.LastAppliedBloomMaxIterations}) shadows={(keyLight != null ? keyLight.shadows.ToString() : "null")} " +
                                $"ssrtOff={advCtrl.LastAppliedSsrtMenuOff:F0} fov={advCtrl.LastAppliedFoveatedRenderingLevel:F2}");
                            if (!tierOk)
                            {
                                allFourTiersOk = false;
                                errors.Add($"Tier {q} check failed: urp={urpMatch} scale={scaleMatch} msaa={msaaMatch} depth={depthMatch} opaque={opaqueMatch} mip={mipMatch} skin4={skin4Match} cam={camMatch} light={lightMatch} ssrt={ssrtMatch} bounce={bounceMatch} bloom={bloomLiveMatch} fov={fovMatch}");
                            }
                        }
                        pcRuntimeTiersOk = allFourTiersOk;

                        // Test Quest 3 (Android) lock: saves tier 3 first on PC, then switches to Quest lock ->
                        // MUST lock to 0 (低), hide BOTH QualitySection & DeviceSection, collapse layout cleanly, and omit MFP/Intiface sync!
                        advCtrl.SetShaderQualityIndex(3);
                        MfpPlatformGuard.QuestStandaloneOmitOverrideForTesting = true;
                        advCtrl.SetQuestQualityLockOverrideForTesting(true);
                        advCtrl.InitializeState();
                        advCtrl.SetShaderQualityIndex(3); // Must remain locked to 0
                        advCtrl.ToggleDeviceConnection();
                        advCtrl.ToggleDeviceRunning();
                        advCtrl.SetDeviceDelayMs(80);
                        Canvas.ForceUpdateCanvases();

                        var questRp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                        bool lockedZeroOk = advCtrl.IsQualityLockedToLow &&
                                            advCtrl.ShaderQualityIndex == 0 &&
                                            questRp != null && string.Equals(questRp.name, "Quality Low URP Config", StringComparison.Ordinal) &&
                                            Mathf.Abs(advCtrl.LastAppliedSsrtMenuOff - 1f) < 1e-3f &&
                                            !mainCam.allowHDR && !urpCam.renderPostProcessing &&
                                            (keyLight == null || keyLight.shadows == LightShadows.Soft);
                        bool qualityRowHiddenOk = !advCtrl.IsQualitySectionVisible;
                        bool deviceRowHiddenOk = !advCtrl.IsDeviceSectionVisible && advCtrl.IsDeviceSyncOmitted &&
                                                 !advCtrl.IsDeviceConnected && !advCtrl.IsDeviceRunning &&
                                                 advCtrl.DeviceDelayMs == AdvancedSettingsController.DefaultDeviceDelayMs;

                        // Verify MFP/Intiface runtime components refuse to start on Quest 3 standalone
                        var wsServer = UnityEngine.Object.FindFirstObjectByType<MfpOfsWebSocketServer>(FindObjectsInactive.Include);
                        var udpRecv = UnityEngine.Object.FindFirstObjectByType<MfpTCodeUdpReceiver>(FindObjectsInactive.Include);
                        var intiface = UnityEngine.Object.FindFirstObjectByType<IntifaceButtplugClient>(FindObjectsInactive.Include);
                        bool mfpOmittedOk = true;
                        if (wsServer != null)
                            mfpOmittedOk &= !wsServer.StartServer() && !wsServer.IsRunning;
                        if (udpRecv != null)
                            mfpOmittedOk &= !udpRecv.StartReceiver() && !udpRecv.IsRunning;
                        if (intiface != null)
                        {
                            intiface.StartClient();
                            mfpOmittedOk &= !intiface.IsRunning;
                        }

                        float qLangY = advCtrl.LanguageSectionRect != null ? advCtrl.LanguageSectionRect.anchoredPosition.y : 0f;
                        float qResetY = advCtrl.ResetButtonRect != null ? advCtrl.ResetButtonRect.anchoredPosition.y : 0f;
                        float qContentH = advCtrl.ScrollContentRect != null ? advCtrl.ScrollContentRect.sizeDelta.y : 0f;

                        float expectedShift = Mathf.Abs(pcLangY - pcQualityY);
                        bool layoutCollapsedOk =
                            Mathf.Abs(qLangY - pcQualityY) <= 1f &&
                            Mathf.Abs((qLangY - pcLangY) - expectedShift) <= 1f &&
                            Mathf.Abs((qResetY - pcResetY) - expectedShift) <= 1f &&
                            Mathf.Abs((pcContentH - qContentH) - expectedShift) <= 1f;

                        // Restore PC mode and verify layout restores 1:1
                        MfpPlatformGuard.QuestStandaloneOmitOverrideForTesting = null;
                        advCtrl.SetQuestQualityLockOverrideForTesting(false);
                        Canvas.ForceUpdateCanvases();
                        bool restoredPcLayoutOk =
                            advCtrl.IsQualitySectionVisible &&
                            advCtrl.IsDeviceSectionVisible &&
                            !advCtrl.IsDeviceSyncOmitted &&
                            Mathf.Abs(advCtrl.DeviceSectionRect.anchoredPosition.y - pcDeviceY) <= 0.5f &&
                            Mathf.Abs(advCtrl.LanguageSectionRect.anchoredPosition.y - pcLangY) <= 0.5f &&
                            Mathf.Abs(advCtrl.ResetButtonRect.anchoredPosition.y - pcResetY) <= 0.5f &&
                            Mathf.Abs(advCtrl.ScrollContentRect.sizeDelta.y - pcContentH) <= 0.5f;

                        questLockAndUiCollapseOk = lockedZeroOk && qualityRowHiddenOk && deviceRowHiddenOk && mfpOmittedOk && layoutCollapsedOk && restoredPcLayoutOk;
                        Debug.Log(
                            $"GRAPHICS_QUALITY_QUEST_LOCK: ok={questLockAndUiCollapseOk} lockedZero={lockedZeroOk} qualHidden={qualityRowHiddenOk} " +
                            $"devHidden={deviceRowHiddenOk} mfpOmitted={mfpOmittedOk} " +
                            $"collapsed={layoutCollapsedOk}(shift={expectedShift:F1},langY:{pcLangY:F0}->{qLangY:F0},resetY:{pcResetY:F0}->{qResetY:F0},contentH:{pcContentH:F0}->{qContentH:F0}) " +
                            $"restoredPc={restoredPcLayoutOk}");
                        if (!questLockAndUiCollapseOk)
                            errors.Add($"Quest lock check failed: lockedZero={lockedZeroOk} qualHidden={qualityRowHiddenOk} devHidden={deviceRowHiddenOk} mfpOmitted={mfpOmittedOk} collapsed={layoutCollapsedOk} restored={restoredPcLayoutOk}");

                        // Verify serialized MilltinaRealisticVolumeProfile.asset on disk was NEVER mutated by runtime Bloom toggles
                        if (diskVolProfile != null && diskVolProfile.TryGet<Bloom>(out var diskBloomAfter))
                        {
                            volumeAssetUntouchedOk =
                                diskBloomAfter.active == origDiskBloomActive &&
                                diskBloomAfter.downscale.value == origDiskBloomDownscale &&
                                diskBloomAfter.maxIterations.value == origDiskBloomMax;
                            if (!volumeAssetUntouchedOk)
                                errors.Add($"Disk VolumeProfile was mutated! active:{origDiskBloomActive}->{diskBloomAfter.active}, downscale:{origDiskBloomDownscale}->{diskBloomAfter.downscale.value}, maxIter:{origDiskBloomMax}->{diskBloomAfter.maxIterations.value}");
                        }
                        else
                        {
                            volumeAssetUntouchedOk = true;
                        }
                    }
                    finally
                    {
                        MfpPlatformGuard.QuestStandaloneOmitOverrideForTesting = null;
                        advCtrl.SetQuestQualityLockOverrideForTesting(null);
                        advCtrl.SetCustomSaveFilePathForTesting(null);
                        advCtrl.CleanupRuntimeVolumeProfile();
                        advCtrl.SetAllowUnityQualityLevelSwitchInEditModeForTesting(false);
                        if (File.Exists(tmpSave)) { try { File.Delete(tmpSave); } catch { } }

                        QualitySettings.SetQualityLevel(origQualityLevel, applyExpensiveChanges: true);
                        if (mainCam != null) mainCam.allowHDR = origCamHdr;
                        if (urpCam != null)
                        {
                            urpCam.renderPostProcessing = origCamPost;
                            urpCam.requiresDepthOption = origCamDepth;
                        }
                        if (keyLight != null) keyLight.shadows = origKeyShadows;
                    }
                }
            }

            bool allOk = errors.Count == 0 && urpAssetsOk && qualitySettingsAssetOk && openXrFoveationOk &&
                         pcRuntimeTiersOk && questLockAndUiCollapseOk && volumeAssetUntouchedOk;
            foreach (string e in errors)
                Debug.LogError("GRAPHICS_QUALITY_ERROR: " + e);

            Debug.Log(
                $"GRAPHICS_QUALITY_DIAG: ok={allOk} diagnoseOnly={diagnoseOnly} urpAssetsOk={urpAssetsOk} " +
                $"qualitySettingsAssetOk={qualitySettingsAssetOk} openXrFoveationOk={openXrFoveationOk} " +
                $"pcRuntimeTiersOk={pcRuntimeTiersOk} questLockAndUiCollapseOk={questLockAndUiCollapseOk} " +
                $"volumeAssetUntouchedOk={volumeAssetUntouchedOk} errors={errors.Count}");
            Debug.Log(
                $"RESULT_JSON: {{\"ok\":{(allOk ? "true" : "false")},\"diagnoseOnly\":{(diagnoseOnly ? "true" : "false")}," +
                $"\"urpAssetsOk\":{(urpAssetsOk ? "true" : "false")},\"qualitySettingsAssetOk\":{(qualitySettingsAssetOk ? "true" : "false")}," +
                $"\"openXrFoveationOk\":{(openXrFoveationOk ? "true" : "false")},\"pcRuntimeTiersOk\":{(pcRuntimeTiersOk ? "true" : "false")}," +
                $"\"questLockAndUiCollapseOk\":{(questLockAndUiCollapseOk ? "true" : "false")},\"volumeAssetUntouchedOk\":{(volumeAssetUntouchedOk ? "true" : "false")}," +
                $"\"errors\":{errors.Count}}}");
        }

        private static UniversalRenderPipelineAsset EnsureConfiguredUrpAsset(UrpTierSpec spec, List<string> errors)
        {
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(spec.assetPath);
            if (urp == null)
            {
                if (!AssetDatabase.CopyAsset(QualityUltraUrpAssetPath, spec.assetPath))
                {
                    errors.Add($"Failed to copy baseline URP asset to '{spec.assetPath}'");
                    return null;
                }
                AssetDatabase.ImportAsset(spec.assetPath, ImportAssetOptions.ForceSynchronousImport);
                urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(spec.assetPath);
                if (urp == null)
                {
                    errors.Add($"Copied URP asset could not be loaded at '{spec.assetPath}'");
                    return null;
                }
            }

            var rendererData = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(spec.rendererPresetPath);
            if (rendererData == null)
            {
                errors.Add($"Missing URP renderer preset '{spec.rendererPresetPath}' for '{spec.assetPath}'");
                return null;
            }

            urp.renderScale = spec.renderScale;
            urp.msaaSampleCount = spec.msaa;
            urp.supportsHDR = spec.supportsHdr;
            urp.colorGradingMode = spec.colorGradingMode;
            urp.colorGradingLutSize = spec.colorGradingLutSize;
            urp.supportsCameraDepthTexture = spec.requireDepthTexture;
            urp.supportsCameraOpaqueTexture = spec.requireOpaqueTexture;
            urp.shadowDistance = spec.shadowDistance;
            urp.shadowCascadeCount = spec.shadowCascadeCount;
            urp.maxAdditionalLightsCount = spec.additionalLightsLimit;

            var so = new SerializedObject(urp);
            SetSerializedInt(so, "m_OpaqueDownsampling", (int)spec.opaqueDownsampling);
            var rendererList = so.FindProperty("m_RendererDataList");
            if (rendererList != null && rendererList.isArray)
            {
                rendererList.arraySize = 1;
                rendererList.GetArrayElementAtIndex(0).objectReferenceValue = rendererData;
            }
            SetSerializedInt(so, "m_DefaultRendererIndex", 0);
            SetSerializedInt(so, "m_MainLightRenderingMode", (int)LightRenderingMode.PerPixel);
            SetSerializedBool(so, "m_MainLightShadowsSupported", spec.mainLightShadowsSupported);
            SetSerializedInt(so, "m_MainLightShadowmapResolution", spec.mainLightShadowResolution);
            SetSerializedBool(so, "m_SoftShadowsSupported", spec.softShadowsSupported);
            SetSerializedInt(so, "m_SoftShadowQuality", spec.softShadowQualityInt);
            SetSerializedInt(so, "m_AdditionalLightsRenderingMode", spec.additionalLightsModeInt);
            SetSerializedInt(so, "m_AdditionalLightsPerObjectLimit", spec.additionalLightsLimit);
            SetSerializedBool(so, "m_AdditionalLightShadowsSupported", false);
            SetSerializedBool(so, "m_ReflectionProbeBlending", spec.reflectionProbeBlending);
            SetSerializedBool(so, "m_ReflectionProbeBoxProjection", spec.reflectionProbeBoxProjection);
            SetSerializedFloat(so, "m_ShadowDepthBias", 1.0f);
            SetSerializedFloat(so, "m_ShadowNormalBias", 0.0f);
            SetSerializedBool(so, "m_UseSRPBatcher", true);
            SetSerializedInt(so, "m_PrefilteringModeAdditionalLight", spec.additionalLightsLimit > 0 ? 4 : 0);
            SetSerializedBool(so, "m_PrefilterSoftShadows", spec.softShadowsSupported);
            SetSerializedBool(so, "m_PrefilterSoftShadowsQualityLow", spec.prefilterSoftShadowsLow);
            SetSerializedBool(so, "m_PrefilterSoftShadowsQualityMedium", spec.prefilterSoftShadowsMed);
            SetSerializedBool(so, "m_PrefilterSoftShadowsQualityHigh", spec.prefilterSoftShadowsHigh);

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(urp);
            return urp;
        }

        private static void ConfigureProjectQualitySettingsAsset(
            UniversalRenderPipelineAsset lowUrp,
            UniversalRenderPipelineAsset medUrp,
            UniversalRenderPipelineAsset highUrp,
            UniversalRenderPipelineAsset ultraUrp,
            List<string> errors)
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
            if (assets == null || assets.Length == 0 || assets[0] == null)
            {
                errors.Add("Failed to load ProjectSettings/QualitySettings.asset");
                return;
            }

            var so = new SerializedObject(assets[0]);
            var levels = so.FindProperty("m_QualitySettings");
            if (levels == null || !levels.isArray || levels.arraySize < 6)
            {
                errors.Add($"Unexpected QualitySettings levels count: {(levels != null ? levels.arraySize : -1)}");
                return;
            }

            int lowIdx = -1;
            int ultraIdx = -1;
            for (int i = 0; i < levels.arraySize; i++)
            {
                SerializedProperty lv = levels.GetArrayElementAtIndex(i);
                string lvName = lv.FindPropertyRelative("name")?.stringValue ?? string.Empty;

                if (string.Equals(lvName, "Very Low", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(lvName, "Low", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.Equals(lvName, "Low", StringComparison.OrdinalIgnoreCase)) lowIdx = i;
                    SetQualityLevelProps(lv, lowUrp, shadows: 2, shadowRes: 1, shadowDist: 4.5f, mipLimit: 0, aniso: 1, aa: 4, lodBias: 1.0f);
                }
                else if (string.Equals(lvName, "Medium", StringComparison.OrdinalIgnoreCase))
                {
                    SetQualityLevelProps(lv, medUrp, shadows: 2, shadowRes: 1, shadowDist: 6.0f, mipLimit: 0, aniso: 1, aa: 4, lodBias: 1.0f);
                }
                else if (string.Equals(lvName, "High", StringComparison.OrdinalIgnoreCase))
                {
                    SetQualityLevelProps(lv, highUrp, shadows: 2, shadowRes: 2, shadowDist: 8.0f, mipLimit: 0, aniso: 2, aa: 4, lodBias: 1.5f);
                }
                else // Very High / Ultra
                {
                    if (string.Equals(lvName, "Ultra", StringComparison.OrdinalIgnoreCase)) ultraIdx = i;
                    SetQualityLevelProps(lv, ultraUrp, shadows: 2, shadowRes: 2, shadowDist: 10.0f, mipLimit: 0, aniso: 2, aa: 8, lodBias: 2.0f);
                }
            }

            // Ensure Android platform default is Low (Quest 3 standalone frame-0 Low URP) and Standalone/Editor stays Ultra
            var perPlatform = so.FindProperty("m_PerPlatformDefaultQuality");
            if (perPlatform != null && perPlatform.isArray)
            {
                for (int i = 0; i < perPlatform.arraySize; i++)
                {
                    SerializedProperty pair = perPlatform.GetArrayElementAtIndex(i);
                    SerializedProperty key = pair.FindPropertyRelative("first");
                    SerializedProperty val = pair.FindPropertyRelative("second");
                    if (key == null || val == null) continue;
                    if (string.Equals(key.stringValue, "Android", StringComparison.OrdinalIgnoreCase) && lowIdx >= 0)
                        val.intValue = lowIdx;
                    else if (string.Equals(key.stringValue, "Standalone", StringComparison.OrdinalIgnoreCase) && ultraIdx >= 0)
                        val.intValue = ultraIdx;
                }
            }

            if (ultraIdx >= 0)
                SetSerializedInt(so, "m_CurrentQuality", ultraIdx);

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(assets[0]);
        }

        private static void SetQualityLevelProps(
            SerializedProperty lv,
            UniversalRenderPipelineAsset urp,
            int shadows,
            int shadowRes,
            float shadowDist,
            int mipLimit,
            int aniso,
            int aa,
            float lodBias)
        {
            SetRelObj(lv, "customRenderPipeline", urp);
            SetRelInt(lv, "shadows", shadows);
            SetRelInt(lv, "shadowResolution", shadowRes);
            SetRelFloat(lv, "shadowDistance", shadowDist);
            SetRelInt(lv, "skinWeights", 4); // CRITICAL: Always 4-bone skinning across all tiers!
            SetRelInt(lv, "globalTextureMipmapLimit", mipLimit);
            SetRelInt(lv, "anisotropicTextures", aniso);
            SetRelInt(lv, "antiAliasing", aa);
            SetRelFloat(lv, "lodBias", lodBias);
        }

        private static void ConfigureAndroidOpenXrFoveatedRendering(List<string> errors)
        {
            UnityEngine.Object[] objs = AssetDatabase.LoadAllAssetsAtPath(OpenXrPackageSettingsAssetPath);
            if (objs == null || objs.Length == 0)
            {
                errors.Add($"Failed to load '{OpenXrPackageSettingsAssetPath}'");
                return;
            }

            bool foundAndroidSettings = false;
            bool foundAndroidFoveation = false;
            for (int i = 0; i < objs.Length; i++)
            {
                UnityEngine.Object obj = objs[i];
                if (obj == null) continue;

                if (string.Equals(obj.name, "Android", StringComparison.Ordinal))
                {
                    var so = new SerializedObject(obj);
                    var apiProp = so.FindProperty("m_foveatedRenderingApi");
                    var discardProp = so.FindProperty("m_optimizeBufferDiscards");
                    if (apiProp != null) apiProp.intValue = 0; // Keep SRP Foveated Rendering OFF on Quest 3 Vulkan
                    if (discardProp != null) discardProp.boolValue = false; // Avoid Adreno 740 GMEM discard fault
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(obj);
                    foundAndroidSettings = true;
                }
                else if (string.Equals(obj.name, "FoveatedRenderingFeature Android", StringComparison.Ordinal))
                {
                    var so = new SerializedObject(obj);
                    var enProp = so.FindProperty("m_enabled");
                    var subProp = so.FindProperty("enableSubsampledLayout");
                    if (enProp != null) enProp.boolValue = false;
                    if (subProp != null) subProp.boolValue = false;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(obj);
                    foundAndroidFoveation = true;
                }
                else if (string.Equals(obj.name, "AndroidXRSupportFeature Android", StringComparison.Ordinal))
                {
                    // Disable Google Android XR support on Meta Quest 3 builds (avoids android.software.xr.api.SPATIAL conflict)
                    var so = new SerializedObject(obj);
                    var enProp = so.FindProperty("m_enabled");
                    if (enProp != null && enProp.boolValue)
                    {
                        enProp.boolValue = false;
                        so.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(obj);
                    }
                }
            }

            // Disable Native Render Pass on Android Preset.asset (prevents Adreno 740 Preemption Fault with URP Render Graph + OpaqueTexture CopyColor)
            var androidPreset = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(AndroidRendererPresetPath);
            if (androidPreset != null)
            {
                var pso = new SerializedObject(androidPreset);
                var nrp = pso.FindProperty("m_UseNativeRenderPass");
                if (nrp != null && nrp.boolValue)
                {
                    nrp.boolValue = false;
                    pso.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(androidPreset);
                }
            }

            if (!foundAndroidSettings || !foundAndroidFoveation)
                errors.Add($"OpenXR Android foveated settings incomplete: androidSettings={foundAndroidSettings}, feature={foundAndroidFoveation}");
        }

        private static bool VerifyAllUrpTierAssets(List<string> errors)
        {
            bool ok = true;
            ok &= VerifySingleUrpSpec(LowUrpSpec, errors);
            ok &= VerifySingleUrpSpec(MediumUrpSpec, errors);
            ok &= VerifySingleUrpSpec(HighUrpSpec, errors);

            // Verify Ultra baseline (Quality URP Config.asset) stays completely intact
            var ultra = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(QualityUltraUrpAssetPath);
            if (ultra == null)
            {
                errors.Add($"Missing ultra URP asset '{QualityUltraUrpAssetPath}'");
                return false;
            }
            var so = new SerializedObject(ultra);
            int ultraShadowRes = so.FindProperty("m_MainLightShadowmapResolution")?.intValue ?? -1;
            int ultraSoftQual = so.FindProperty("m_SoftShadowQuality")?.intValue ?? -1;
            bool ultraOk =
                Mathf.Abs(ultra.renderScale - 1.0f) < 1e-3f &&
                ultra.msaaSampleCount == 8 &&
                ultra.supportsHDR &&
                ultra.supportsCameraDepthTexture &&
                ultra.supportsCameraOpaqueTexture &&
                ultraShadowRes == 4096 &&
                ultraSoftQual == 2 &&
                Mathf.Abs(ultra.shadowDistance - 10.0f) < 1e-3f;
            if (!ultraOk)
            {
                errors.Add($"Quality URP Config (最高) baseline changed unexpectedly: scale={ultra.renderScale} msaa={ultra.msaaSampleCount} hdr={ultra.supportsHDR} shadowRes={ultraShadowRes} softQual={ultraSoftQual} dist={ultra.shadowDistance}");
                ok = false;
            }
            return ok;
        }

        private static bool VerifySingleUrpSpec(UrpTierSpec spec, List<string> errors)
        {
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(spec.assetPath);
            if (urp == null)
            {
                errors.Add($"Missing URP asset '{spec.assetPath}'");
                return false;
            }
            var so = new SerializedObject(urp);
            int shadowRes = so.FindProperty("m_MainLightShadowmapResolution")?.intValue ?? -1;
            bool mainShadows = so.FindProperty("m_MainLightShadowsSupported")?.boolValue ?? false;
            bool softShadows = so.FindProperty("m_SoftShadowsSupported")?.boolValue ?? false;
            int softQual = so.FindProperty("m_SoftShadowQuality")?.intValue ?? -1;
            int addMode = so.FindProperty("m_AdditionalLightsRenderingMode")?.intValue ?? -1;
            var expectedRenderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(spec.rendererPresetPath);
            var rendererList = so.FindProperty("m_RendererDataList");
            UnityEngine.Object actualRenderer = (rendererList != null && rendererList.isArray && rendererList.arraySize > 0)
                ? rendererList.GetArrayElementAtIndex(0).objectReferenceValue
                : null;

            bool ok =
                actualRenderer == expectedRenderer &&
                Mathf.Abs(urp.renderScale - spec.renderScale) < 1e-3f &&
                urp.msaaSampleCount == spec.msaa &&
                urp.supportsHDR == spec.supportsHdr &&
                urp.colorGradingMode == spec.colorGradingMode &&
                urp.supportsCameraDepthTexture == spec.requireDepthTexture &&
                urp.supportsCameraOpaqueTexture == spec.requireOpaqueTexture &&
                urp.opaqueDownsampling == spec.opaqueDownsampling &&
                mainShadows == spec.mainLightShadowsSupported &&
                shadowRes == spec.mainLightShadowResolution &&
                Mathf.Abs(urp.shadowDistance - spec.shadowDistance) < 1e-3f &&
                softShadows == spec.softShadowsSupported &&
                (!spec.softShadowsSupported || softQual == spec.softShadowQualityInt) &&
                addMode == spec.additionalLightsModeInt &&
                urp.maxAdditionalLightsCount == spec.additionalLightsLimit;

            if (!ok)
            {
                errors.Add(
                    $"URP spec mismatch for '{spec.assetPath}': renderer={(actualRenderer != null ? actualRenderer.name : "null")} " +
                    $"scale={urp.renderScale:F2} msaa={urp.msaaSampleCount} hdr={urp.supportsHDR} depth={urp.supportsCameraDepthTexture} " +
                    $"opaque={urp.supportsCameraOpaqueTexture}({urp.opaqueDownsampling}) shadow={mainShadows}/{shadowRes}/{urp.shadowDistance:F1}/soft={softShadows}({softQual}) add={addMode}/{urp.maxAdditionalLightsCount}");
            }
            return ok;
        }

        private static bool VerifyProjectQualitySettingsAsset(List<string> errors)
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
            if (assets == null || assets.Length == 0 || assets[0] == null)
            {
                errors.Add("Missing ProjectSettings/QualitySettings.asset");
                return false;
            }

            var lowUrp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(QualityLowUrpAssetPath);
            var medUrp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(QualityMediumUrpAssetPath);
            var highUrp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(QualityHighUrpAssetPath);
            var ultraUrp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(QualityUltraUrpAssetPath);

            var so = new SerializedObject(assets[0]);
            var levels = so.FindProperty("m_QualitySettings");
            if (levels == null || !levels.isArray || levels.arraySize < 6)
            {
                errors.Add("Invalid QualitySettings levels array");
                return false;
            }

            bool ok = true;
            int lowIdx = -1;
            for (int i = 0; i < levels.arraySize; i++)
            {
                SerializedProperty lv = levels.GetArrayElementAtIndex(i);
                string lvName = lv.FindPropertyRelative("name")?.stringValue ?? string.Empty;
                int skin = lv.FindPropertyRelative("skinWeights")?.intValue ?? -1;
                int mip = lv.FindPropertyRelative("globalTextureMipmapLimit")?.intValue ?? -1;
                UnityEngine.Object rp = lv.FindPropertyRelative("customRenderPipeline")?.objectReferenceValue;

                if (skin != 4)
                {
                    errors.Add($"Quality level '{lvName}' skinWeights={skin} != 4");
                    ok = false;
                }

                if (string.Equals(lvName, "Low", StringComparison.OrdinalIgnoreCase))
                {
                    lowIdx = i;
                    if (rp != lowUrp || mip != 0) { errors.Add($"Quality 'Low' mismatch: rp={(rp != null ? rp.name : "null")} mip={mip}"); ok = false; }
                }
                else if (string.Equals(lvName, "Medium", StringComparison.OrdinalIgnoreCase))
                {
                    if (rp != medUrp || mip != 0) { errors.Add($"Quality 'Medium' mismatch: rp={(rp != null ? rp.name : "null")} mip={mip}"); ok = false; }
                }
                else if (string.Equals(lvName, "High", StringComparison.OrdinalIgnoreCase))
                {
                    if (rp != highUrp || mip != 0) { errors.Add($"Quality 'High' mismatch: rp={(rp != null ? rp.name : "null")} mip={mip}"); ok = false; }
                }
                else if (string.Equals(lvName, "Ultra", StringComparison.OrdinalIgnoreCase))
                {
                    if (rp != ultraUrp || mip != 0) { errors.Add($"Quality 'Ultra' mismatch: rp={(rp != null ? rp.name : "null")} mip={mip}"); ok = false; }
                }
            }

            var perPlatform = so.FindProperty("m_PerPlatformDefaultQuality");
            int androidDef = -1;
            if (perPlatform != null && perPlatform.isArray)
            {
                for (int i = 0; i < perPlatform.arraySize; i++)
                {
                    SerializedProperty pair = perPlatform.GetArrayElementAtIndex(i);
                    string k = pair.FindPropertyRelative("first")?.stringValue ?? string.Empty;
                    if (string.Equals(k, "Android", StringComparison.OrdinalIgnoreCase))
                        androidDef = pair.FindPropertyRelative("second")?.intValue ?? -1;
                }
            }
            if (lowIdx < 0 || androidDef != lowIdx)
            {
                errors.Add($"Android default quality index={androidDef}, expected Low index={lowIdx}");
                ok = false;
            }
            return ok;
        }

        private static bool VerifyAndroidOpenXrFoveatedRendering(List<string> errors)
        {
            UnityEngine.Object[] objs = AssetDatabase.LoadAllAssetsAtPath(OpenXrPackageSettingsAssetPath);
            if (objs == null || objs.Length == 0)
            {
                errors.Add($"Missing '{OpenXrPackageSettingsAssetPath}'");
                return false;
            }

            int apiVal = -1;
            bool optimizeDiscards = true;
            bool featureEnabled = false;
            bool subsampled = false;
            bool anyAndroidXrEnabled = false;
            for (int i = 0; i < objs.Length; i++)
            {
                UnityEngine.Object obj = objs[i];
                if (obj == null) continue;
                if (string.Equals(obj.name, "Android", StringComparison.Ordinal))
                {
                    var so = new SerializedObject(obj);
                    apiVal = so.FindProperty("m_foveatedRenderingApi")?.intValue ?? -1;
                    optimizeDiscards = so.FindProperty("m_optimizeBufferDiscards")?.boolValue ?? true;
                }
                else if (string.Equals(obj.name, "FoveatedRenderingFeature Android", StringComparison.Ordinal))
                {
                    var so = new SerializedObject(obj);
                    featureEnabled = so.FindProperty("m_enabled")?.boolValue ?? false;
                    subsampled = so.FindProperty("enableSubsampledLayout")?.boolValue ?? false;
                }
                else if (string.Equals(obj.name, "AndroidXRSupportFeature Android", StringComparison.Ordinal))
                {
                    var so = new SerializedObject(obj);
                    if (so.FindProperty("m_enabled")?.boolValue ?? false)
                        anyAndroidXrEnabled = true;
                }
            }

            bool nativeRenderPassOff = true;
            var androidPreset = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(AndroidRendererPresetPath);
            if (androidPreset != null)
            {
                var pso = new SerializedObject(androidPreset);
                nativeRenderPassOff = !(pso.FindProperty("m_UseNativeRenderPass")?.boolValue ?? false);
            }

            bool ok = apiVal == 0 && !optimizeDiscards && !featureEnabled && !subsampled && !anyAndroidXrEnabled && nativeRenderPassOff;
            if (!ok)
                errors.Add($"OpenXR/Android Vulkan safety mismatch: api={apiVal}, optimizeDiscards={optimizeDiscards}, fovEnabled={featureEnabled}, subsampled={subsampled}, androidXr={anyAndroidXrEnabled}, nrpOff={nativeRenderPassOff}");
            return ok;
        }

        /// <summary>
        /// GPU real-render verification (-Graphics required):
        ///   1) Renders Scene 2 Lap M1 (Daytime Lv4) across all 4 graphics quality tiers (低 / 中 / 高 / 最高)
        ///      with real URP asset switching, verifying non-black output, mosaic visibility, and clean brightness balance.
        ///   2) Renders Tab 3 UI in PC mode (品質 row visible) vs Quest 3 locked mode (品質 row hidden &amp; collapsed).
        ///   Saves composite comparison PNGs under work_unity/previews/graphics_quality/.
        /// </summary>
        public static void VerifyGraphicsQualityGpuBatch()
        {
            string outDir = GetArg("-outDir", "work_unity/previews/graphics_quality");
            string absOutDir = Path.IsPathRooted(outDir)
                ? outDir
                : Path.GetFullPath(Path.Combine(Application.dataPath, "../..", outDir));
            Directory.CreateDirectory(absOutDir);

            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError("GFX_GPU_ERROR: Failed to open MilltinaPlayableScene.unity");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var advCtrl = menuCtrl != null ? menuCtrl.AdvancedSettings : UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
            var milltina = menuCtrl != null && menuCtrl.TargetAnimator != null ? menuCtrl.TargetAnimator.gameObject : GameObject.Find("Milltina");
            var mainCam = Camera.main;
            var urpCam = mainCam != null ? mainCam.GetComponent<UniversalAdditionalCameraData>() : null;
            if (menuCtrl == null || advCtrl == null || milltina == null || mainCam == null || urpCam == null)
            {
                Debug.LogError("GFX_GPU_ERROR: Missing core scene objects");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            int origQualityLevel = QualitySettings.GetQualityLevel();
            bool origCamHdr = mainCam.allowHDR;
            bool origCamPost = urpCam.renderPostProcessing;
            CameraOverrideOption origCamDepth = urpCam.requiresDepthOption;
            Light keyLight = null;
            foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (l != null && string.Equals(l.gameObject.name, "StudioKeyLight", StringComparison.Ordinal))
                {
                    keyLight = l;
                    break;
                }
            }
            LightShadows origKeyShadows = keyLight != null ? keyLight.shadows : LightShadows.Soft;

            // RTX 50-series transparent lilToon TDR guard (in-memory only)
            var swappedMats = new List<(Material mat, Shader origSh)>();
            Shader lilCutout = Shader.Find("Hidden/lilToonCutout");
            if (lilCutout != null)
            {
                var visited = new HashSet<Material>();
                foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (r == null || r.sharedMaterials == null) continue;
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null || m.shader == null || !visited.Add(m)) continue;
                        if (m.shader.name.IndexOf("lilToonTransparent", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            swappedMats.Add((m, m.shader));
                            m.shader = lilCutout;
                        }
                    }
                }
            }

            var smrOrig = new Dictionary<SkinnedMeshRenderer, (bool forceRecalc, bool offscreen)>();
            foreach (var s in UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (s == null) continue;
                smrOrig[s] = (s.forceMatrixRecalculationPerRender, s.updateWhenOffscreen);
                s.forceMatrixRecalculationPerRender = true;
                s.updateWhenOffscreen = true;
            }

            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;

            GameObject cam3dGo = null;
            GameObject uiCamGo = null;
            RenderTexture rt3d = null;
            RenderTexture rtUi = null;
            Texture2D tex3d = null;
            Texture2D texUi = null;
            Texture2D sheet3d = null;
            Texture2D sheetUi = null;

            bool ok3d = true;
            bool okUi = false;
            float[] tierLuma = new float[4];
            float[] tierDiffFromUltra = new float[4];
            string tiersPngPath = Path.Combine(absOutDir, "graphics_quality_4tiers_scene.png");
            string uiPngPath = Path.Combine(absOutDir, "graphics_quality_ui_pc_vs_quest.png");

            try
            {
                advCtrl.SetAllowUnityQualityLevelSwitchInEditModeForTesting(true);
                advCtrl.SetQuestQualityLockOverrideForTesting(false);
                advCtrl.BindSceneCharacter(milltina);
                advCtrl.InitializeState();
                advCtrl.SetBrightnessLevel(4); // Daytime Lv4 so shadow, bloom, and lilSSRT differences are clearly observable

                // Step Scene 0 Kneel M0 into a clean pose showing character + bed shadow + plug mosaic
                var anim = milltina.GetComponent<Animator>();
                var kneelCtrl = milltina.GetComponent<KneelUprightPartnerController>();
                var softBody = milltina.GetComponent<SoftBodyBreastController>();
                var handRig = milltina.GetComponent<SelfHandBreastRigController>();
                var gpz = milltina.GetComponent<GPZOpenXRContactBridge>();
                var plugCtrl = milltina.GetComponent<RuntimePlugVisualController>();
                if (anim != null && kneelCtrl != null)
                {
                    anim.Rebind();
                    anim.SetInteger("PostureMode", 0);
                    anim.SetInteger("MotionIndex", 0);
                    anim.SetFloat("MotionSpeed", 1f);
                    for (int s = 0; s < 24; s++)
                    {
                        float dt = 1f / 30f;
                        anim.Update(dt);
                        kneelCtrl.StepPreSoftBody(dt);
                        if (handRig != null && handRig.enabled) handRig.StepHandFit(dt);
                        if (softBody != null) softBody.StepSoftBody(dt);
                        if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                        if (plugCtrl != null) plugCtrl.StepPlugVisualSync();
                    }
                }

                // Hide menu during 3D captures
                bool origMenuActive = menuCtrl.gameObject.activeSelf;
                Canvas menuCanvas = menuCtrl.GetComponentInChildren<Canvas>(true);
                bool origCanvasEnabled = menuCanvas != null && menuCanvas.enabled;
                if (menuCanvas != null) menuCanvas.enabled = false;

                const int W = 960;
                const int H = 540;
                rt3d = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                tex3d = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
                cam3dGo = new GameObject("GfxQualityVerifyCam3D");
                var cam3d = cam3dGo.AddComponent<Camera>();
                cam3d.fieldOfView = 42f;
                cam3d.nearClipPlane = 0.05f;
                cam3d.farClipPlane = 30f;
                cam3d.clearFlags = CameraClearFlags.SolidColor;
                cam3d.backgroundColor = mainCam.backgroundColor;
                cam3d.cullingMask = ~(1 << 5);
                cam3d.stereoTargetEye = StereoTargetEyeMask.None;
                cam3d.targetTexture = rt3d;
                var cam3dUrp = cam3dGo.AddComponent<UniversalAdditionalCameraData>();

                Vector3 lookPt = milltina.transform.position + Vector3.up * 0.86f + milltina.transform.forward * 0.20f;
                cam3dGo.transform.position = lookPt + milltina.transform.right * 0.72f + Vector3.up * 0.28f + milltina.transform.forward * 0.65f;
                cam3dGo.transform.LookAt(lookPt, Vector3.up);

                Color32[][] tierPixels = new Color32[4][];
                for (int q = 0; q < 4; q++)
                {
                    advCtrl.SetShaderQualityIndex(q);
                    cam3d.allowHDR = mainCam.allowHDR;
                    cam3d.allowMSAA = true;
                    cam3dUrp.renderPostProcessing = urpCam.renderPostProcessing;
                    cam3dUrp.requiresDepthOption = urpCam.requiresDepthOption;
                    cam3dUrp.requiresColorOption = urpCam.requiresColorOption;

                    cam3d.Render();
                    GL.Flush();
                    cam3d.Render();

                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt3d;
                    tex3d.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    tex3d.Apply(false, false);
                    RenderTexture.active = prev;
                    tierPixels[q] = tex3d.GetPixels32();

                    double sumLuma = 0;
                    int nonBlack = 0;
                    for (int i = 0; i < tierPixels[q].Length; i++)
                    {
                        Color32 c = tierPixels[q][i];
                        float y = (0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) / 255f;
                        sumLuma += y;
                        if (c.r > 8 || c.g > 8 || c.b > 8) nonBlack++;
                    }
                    tierLuma[q] = (float)(sumLuma / tierPixels[q].Length);
                    if (nonBlack < tierPixels[q].Length / 2 || tierLuma[q] < 0.05f || tierLuma[q] > 0.95f)
                        ok3d = false;
                }

                for (int q = 0; q < 4; q++)
                {
                    double diffSum = 0;
                    for (int i = 0; i < tierPixels[q].Length; i++)
                    {
                        Color32 a = tierPixels[q][i];
                        Color32 b = tierPixels[3][i];
                        diffSum += (Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b)) / (3.0 * 255.0);
                    }
                    tierDiffFromUltra[q] = (float)(diffSum / tierPixels[q].Length);
                }

                // Compose 2x2 contact sheet (TopLeft=Low, TopRight=Med, BotLeft=High, BotRight=Ultra)
                sheet3d = new Texture2D(W * 2, H * 2, TextureFormat.RGBA32, false, false);
                sheet3d.SetPixels32(0, H, W, H, tierPixels[0]);
                sheet3d.SetPixels32(W, H, W, H, tierPixels[1]);
                sheet3d.SetPixels32(0, 0, W, H, tierPixels[2]);
                sheet3d.SetPixels32(W, 0, W, H, tierPixels[3]);
                sheet3d.Apply(false, false);
                File.WriteAllBytes(tiersPngPath, sheet3d.EncodeToPNG());

                // Part B: Render Tab 3 UI (bottom half) in PC mode (品質 visible) vs Quest 3 locked mode (品質 hidden & collapsed)
                menuCtrl.gameObject.SetActive(true);
                if (menuCanvas != null)
                {
                    menuCanvas.gameObject.SetActive(true);
                    menuCanvas.enabled = true;
                }
                menuCtrl.SelectTab(3);
                advCtrl.SetShaderQualityIndex(1); // PC default 中
                Canvas.ForceUpdateCanvases();

                RectTransform panelRt = menuCanvas != null ? menuCanvas.GetComponent<RectTransform>() : null;
                const int UIW = 1024;
                const int UIH = 684;
                rtUi = new RenderTexture(UIW, UIH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                texUi = new Texture2D(UIW, UIH, TextureFormat.RGBA32, false, false);
                uiCamGo = new GameObject("GfxQualityVerifyCamUI");
                var uiCam = uiCamGo.AddComponent<Camera>();
                uiCam.orthographic = true;
                uiCam.nearClipPlane = 0.85f;
                uiCam.farClipPlane = 1.15f;
                uiCam.clearFlags = CameraClearFlags.SolidColor;
                uiCam.backgroundColor = new Color(0.04f, 0.04f, 0.05f, 1f);
                uiCam.cullingMask = ~0;
                uiCam.stereoTargetEye = StereoTargetEyeMask.None;
                uiCam.allowMSAA = false;
                uiCam.targetTexture = rtUi;
                var uiUrp = uiCamGo.AddComponent<UniversalAdditionalCameraData>();
                uiUrp.renderPostProcessing = false;

                Color32[] CaptureUi()
                {
                    Canvas.ForceUpdateCanvases();
                    Vector3[] wc = new Vector3[4];
                    panelRt.GetWorldCorners(wc);
                    Vector3 center = 0.25f * (wc[0] + wc[1] + wc[2] + wc[3]);
                    Vector3 up = (wc[1] - wc[0]).normalized;
                    Vector3 right = (wc[3] - wc[0]).normalized;
                    Vector3 fwd = Vector3.Cross(right, up).normalized;
                    float worldH = Vector3.Distance(wc[1], wc[0]);
                    uiCam.orthographicSize = worldH * 0.52f;
                    uiCamGo.transform.position = center - fwd * 1.0f;
                    uiCamGo.transform.rotation = Quaternion.LookRotation(fwd, up);
                    uiCam.Render();
                    GL.Flush();
                    uiCam.Render();
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rtUi;
                    texUi.ReadPixels(new Rect(0, 0, UIW, UIH), 0, 0);
                    texUi.Apply(false, false);
                    RenderTexture.active = prev;
                    return texUi.GetPixels32();
                }

                if (panelRt != null)
                {
                    advCtrl.SetQuestQualityLockOverrideForTesting(false);
                    advCtrl.SetShaderQualityIndex(1);
                    advCtrl.SetScrollNormalizedPosition(0.28f);
                    Color32[] uiPc = CaptureUi();

                    advCtrl.SetQuestQualityLockOverrideForTesting(true);
                    advCtrl.SetScrollNormalizedPosition(0.28f);
                    Color32[] uiQuest = CaptureUi();

                    int uiDiffPx = 0;
                    for (int i = 0; i < uiPc.Length; i++)
                    {
                        if (Mathf.Abs(uiPc[i].r - uiQuest[i].r) + Mathf.Abs(uiPc[i].g - uiQuest[i].g) + Mathf.Abs(uiPc[i].b - uiQuest[i].b) > 18)
                            uiDiffPx++;
                    }
                    okUi = uiDiffPx > 5000;

                    sheetUi = new Texture2D(UIW * 2, UIH, TextureFormat.RGBA32, false, false);
                    sheetUi.SetPixels32(0, 0, UIW, UIH, uiPc);
                    sheetUi.SetPixels32(UIW, 0, UIW, UIH, uiQuest);
                    sheetUi.Apply(false, false);
                    File.WriteAllBytes(uiPngPath, sheetUi.EncodeToPNG());
                    Debug.Log($"GFX_GPU_UI: ok={okUi} pcVsQuestDiffPx={uiDiffPx} out='{uiPngPath}'");
                }

                if (menuCanvas != null) menuCanvas.enabled = origCanvasEnabled;
                menuCtrl.gameObject.SetActive(origMenuActive);
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                foreach (var kv in swappedMats)
                {
                    if (kv.mat != null && kv.origSh != null) kv.mat.shader = kv.origSh;
                }
                foreach (var kv in smrOrig)
                {
                    if (kv.Key != null)
                    {
                        kv.Key.forceMatrixRecalculationPerRender = kv.Value.forceRecalc;
                        kv.Key.updateWhenOffscreen = kv.Value.offscreen;
                    }
                }

                advCtrl.SetQuestQualityLockOverrideForTesting(null);
                advCtrl.CleanupRuntimeVolumeProfile();
                advCtrl.SetAllowUnityQualityLevelSwitchInEditModeForTesting(false);
                QualitySettings.SetQualityLevel(origQualityLevel, applyExpensiveChanges: true);
                mainCam.allowHDR = origCamHdr;
                urpCam.renderPostProcessing = origCamPost;
                urpCam.requiresDepthOption = origCamDepth;
                if (keyLight != null) keyLight.shadows = origKeyShadows;

                if (cam3dGo != null) UnityEngine.Object.DestroyImmediate(cam3dGo);
                if (uiCamGo != null) UnityEngine.Object.DestroyImmediate(uiCamGo);
                if (rt3d != null) { rt3d.Release(); UnityEngine.Object.DestroyImmediate(rt3d); }
                if (rtUi != null) { rtUi.Release(); UnityEngine.Object.DestroyImmediate(rtUi); }
                if (tex3d != null) UnityEngine.Object.DestroyImmediate(tex3d);
                if (texUi != null) UnityEngine.Object.DestroyImmediate(texUi);
                if (sheet3d != null) UnityEngine.Object.DestroyImmediate(sheet3d);
                if (sheetUi != null) UnityEngine.Object.DestroyImmediate(sheetUi);
            }

            bool allOk = ok3d && okUi;
            Debug.Log(
                string.Format(CultureInfo.InvariantCulture,
                    "GFX_GPU_3D: ok={0} luma=[{1:F3},{2:F3},{3:F3},{4:F3}] diffFromUltra=[{5:F4},{6:F4},{7:F4},{8:F4}] out='{9}'",
                    ok3d, tierLuma[0], tierLuma[1], tierLuma[2], tierLuma[3],
                    tierDiffFromUltra[0], tierDiffFromUltra[1], tierDiffFromUltra[2], tierDiffFromUltra[3], tiersPngPath));
            Debug.Log(
                string.Format(CultureInfo.InvariantCulture,
                    "RESULT_JSON: {{\"ok\":{0},\"ok3d\":{1},\"okUi\":{2},\"lumaLow\":{3:F3},\"lumaMed\":{4:F3},\"lumaHigh\":{5:F3},\"lumaUltra\":{6:F3},\"tiersPng\":\"{7}\",\"uiPng\":\"{8}\"}}",
                    allOk ? "true" : "false", ok3d ? "true" : "false", okUi ? "true" : "false",
                    tierLuma[0], tierLuma[1], tierLuma[2], tierLuma[3],
                    tiersPngPath.Replace("\\", "/"), uiPngPath.Replace("\\", "/")));
        }

        private static void SetSerializedInt(SerializedObject so, string name, int value)
        {
            var p = so.FindProperty(name);
            if (p != null) p.intValue = value;
        }

        private static void SetSerializedFloat(SerializedObject so, string name, float value)
        {
            var p = so.FindProperty(name);
            if (p != null) p.floatValue = value;
        }

        private static void SetSerializedBool(SerializedObject so, string name, bool value)
        {
            var p = so.FindProperty(name);
            if (p != null) p.boolValue = value;
        }

        private static void SetRelInt(SerializedProperty parent, string name, int value)
        {
            var p = parent.FindPropertyRelative(name);
            if (p != null) p.intValue = value;
        }

        private static void SetRelFloat(SerializedProperty parent, string name, float value)
        {
            var p = parent.FindPropertyRelative(name);
            if (p != null) p.floatValue = value;
        }

        private static void SetRelObj(SerializedProperty parent, string name, UnityEngine.Object value)
        {
            var p = parent.FindPropertyRelative(name);
            if (p != null) p.objectReferenceValue = value;
        }
    }
}
#endif
