using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using VRM;
using VRGame.Lipsync;
using VRGame.SoftBody;
using VRGame.UI;
using VRProject.Playable;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        private const string PaizuriAudioFolder = "Assets/Audio/SE/GPZ_A_Paizuri";
        private const string PaizuriCumAudioFolder = "Assets/Audio/SE/Cum";
        private const string CountdownBoldFontPath = "Assets/UI/Fonts/NotoSansJP-Bold SDF.asset";

        private static readonly string[] PaizuriCumClipNames =
        {
            "cum_1.wav", "cum_2.wav", "cum_3.wav"
        };

        private static readonly string[] PaizuriInClipNames =
        {
            "in_01.ogg", "in_02.ogg", "in_03.ogg", "in_04.ogg", "in_05.ogg"
        };

        private static readonly string[] PaizuriOutClipNames =
        {
            "out_01.ogg", "out_02.ogg", "out_03.ogg", "out_04.ogg", "out_05.ogg"
        };

        private static readonly string[] PaizuriSmashClipNames =
        {
            "smash_01.ogg", "smash_02.ogg", "smash_03.ogg", "smash_04.ogg", "smash_05.ogg"
        };

        private static readonly string[] PaizuriSlideClipNames =
        {
            "slide_01.ogg", "slide_02.ogg"
        };

        /// <summary>
        /// Configures AudioImporter settings for the 17 A_Paizuri SE clips, guarantees a single
        /// enabled AudioListener on Main Camera, and wires PaizuriMotionAudioController on Milltina.
        /// </summary>
        private static void ConfigureAndWirePaizuriAudio(
            GameObject characterGo,
            Camera mainCam,
            SettingsMenuController menuCtrl,
            AdvancedSettingsController advSettings,
            SceneTransitionFader sceneFader)
        {
            if (characterGo == null)
                throw new ArgumentNullException(nameof(characterGo));

            // 1. Ensure exactly one enabled AudioListener (on Main Camera)
            if (mainCam != null)
            {
                AudioListener mainListener = mainCam.GetComponent<AudioListener>();
                if (mainListener == null)
                    mainListener = mainCam.gameObject.AddComponent<AudioListener>();
                mainListener.enabled = true;

                AudioListener[] allListeners = UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                for (int i = 0; i < allListeners.Length; i++)
                {
                    if (allListeners[i] != null && allListeners[i] != mainListener)
                        allListeners[i].enabled = false;
                }
            }

            // 2. Configure import settings & load all 17 A_Paizuri clips (fail-fast if any missing)
            AudioClip[] inClips = LoadAndConfigureClips(PaizuriInClipNames, isLoop: false);
            AudioClip[] outClips = LoadAndConfigureClips(PaizuriOutClipNames, isLoop: false);
            AudioClip[] smashClips = LoadAndConfigureClips(PaizuriSmashClipNames, isLoop: false);
            AudioClip[] slideClips = LoadAndConfigureClips(PaizuriSlideClipNames, isLoop: true);

            // 3. Attach & wire PaizuriMotionAudioController on Milltina
            PaizuriMotionAudioController audioCtrl = characterGo.GetComponent<PaizuriMotionAudioController>();
            if (audioCtrl == null)
                audioCtrl = characterGo.AddComponent<PaizuriMotionAudioController>();

            audioCtrl.EditorBindReferences(
                characterGo.GetComponent<GPZOpenXRContactBridge>(),
                characterGo.GetComponent<SoftBodyBreastController>(),
                menuCtrl,
                advSettings,
                sceneFader);
            audioCtrl.EditorAssignClips(inClips, outClips, smashClips, slideClips);
            EditorUtility.SetDirty(audioCtrl);

            // 4. Configure & load GPZ_Cum_01/02.ogg clips, create ClimaxCountdownHud, and wire PlayableVoiceAndCountdownController
            AudioClip[] cumClips = LoadAndConfigureClipsFromFolder(PaizuriCumAudioFolder, PaizuriCumClipNames, isLoop: false);
            TMP_FontAsset boldFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(CountdownBoldFontPath);

            ClimaxCountdownHud hud = UnityEngine.Object.FindFirstObjectByType<ClimaxCountdownHud>(FindObjectsInactive.Include);
            if (hud == null)
            {
                var hudGo = new GameObject("ClimaxCountdownHud");
                hud = hudGo.AddComponent<ClimaxCountdownHud>();
            }
            Material vrGraphicOverlayMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/UI/Materials/SettingsMenu_VrOverlayDefault.mat");
            Material vrTmpOverlayMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/UI/Materials/NotoSansJP-Bold_SDF_VrOverlay.mat");
            hud.EditorBindReferences(mainCam, boldFont, vrGraphicOverlayMat, vrTmpOverlayMat);
            EditorUtility.SetDirty(hud);

            var faceCtrl = characterGo.GetComponent<CharacterFaceExpressionController>()
                        ?? characterGo.GetComponentInChildren<CharacterFaceExpressionController>(true);
            var poseBlender = characterGo.GetComponent<MotionTransitionPoseBlender>()
                           ?? UnityEngine.Object.FindFirstObjectByType<MotionTransitionPoseBlender>(FindObjectsInactive.Include);

            // 4b. Wire PC/VR VoiceSubtitleHud (bottom-center PC overlay + ZTest-Always VR overlay synced with faceController & Tab 3)
            TMP_FontAsset subtitleMedFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/UI/Fonts/NotoSansJP-Medium SDF.asset") ?? boldFont;
            Material vrSubTmpOverlayMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/UI/Materials/NotoSansJP-Medium_SDF_VrOverlay.mat") ?? vrTmpOverlayMat;
            VoiceSubtitleHud subHud = UnityEngine.Object.FindFirstObjectByType<VoiceSubtitleHud>(FindObjectsInactive.Include);
            if (subHud == null)
            {
                var subHudGo = new GameObject("VoiceSubtitleHud");
                subHud = subHudGo.AddComponent<VoiceSubtitleHud>();
            }
            subHud.EditorBindReferences(mainCam, faceCtrl, advSettings, subtitleMedFont, vrGraphicOverlayMat, vrSubTmpOverlayMat);
            EditorUtility.SetDirty(subHud);

            PlayableVoiceAndCountdownController voiceCtrl = characterGo.GetComponent<PlayableVoiceAndCountdownController>();
            if (voiceCtrl == null)
                voiceCtrl = characterGo.AddComponent<PlayableVoiceAndCountdownController>();

            // 4c. Wire commercial-clean RuntimePlugVisualController (GST_HBC_Plug_v01.prefab) across all 5 scenes
            GameObject plugVisualPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlugModelImportTool.DefaultPrefabPath);
            if (plugVisualPrefab != null)
            {
                var plugVisCtrl = characterGo.GetComponent<RuntimePlugVisualController>()
                               ?? characterGo.AddComponent<RuntimePlugVisualController>();
                plugVisCtrl.EditorBindPrefab(plugVisualPrefab, embedMeters: 0.015f);
                EditorUtility.SetDirty(plugVisCtrl);
            }

            voiceCtrl.EditorBindReferences(
                faceCtrl,
                menuCtrl,
                advSettings,
                sceneFader,
                poseBlender,
                characterGo.GetComponent<SoftBodyBreastController>(),
                hud);
            voiceCtrl.EditorAssignCumClips(cumClips);
            EditorUtility.SetDirty(voiceCtrl);

            Debug.Log(
                $"PAIZURI_SE_WIRE: Wired PaizuriMotionAudioController + PlayableVoiceAndCountdownController + ClimaxCountdownHud on '{characterGo.name}' " +
                $"(in={inClips.Length}, out={outClips.Length}, smash={smashClips.Length}, slide={slideClips.Length}, cum={cumClips.Length}, font={(boldFont != null)}, listener={(mainCam != null)})");
        }

        private static AudioClip[] LoadAndConfigureClips(string[] fileNames, bool isLoop)
        {
            return LoadAndConfigureClipsFromFolder(PaizuriAudioFolder, fileNames, isLoop);
        }

        private static AudioClip[] LoadAndConfigureClipsFromFolder(string folder, string[] fileNames, bool isLoop)
        {
            var clips = new AudioClip[fileNames.Length];
            for (int i = 0; i < fileNames.Length; i++)
            {
                string assetPath = $"{folder}/{fileNames[i]}";
                AudioImporter importer = AssetImporter.GetAtPath(assetPath) as AudioImporter;
                if (importer != null)
                {
                    AudioImporterSampleSettings settings = importer.defaultSampleSettings;
                    AudioClipLoadType desiredLoadType = isLoop
                        ? AudioClipLoadType.CompressedInMemory
                        : AudioClipLoadType.DecompressOnLoad;
                    bool dirty = false;
                    if (settings.loadType != desiredLoadType)
                    {
                        settings.loadType = desiredLoadType;
                        dirty = true;
                    }
                    if (settings.compressionFormat != AudioCompressionFormat.Vorbis)
                    {
                        settings.compressionFormat = AudioCompressionFormat.Vorbis;
                        dirty = true;
                    }
                    if (Mathf.Abs(settings.quality - 0.85f) > 0.02f)
                    {
                        settings.quality = 0.85f;
                        dirty = true;
                    }
                    if (dirty)
                    {
                        importer.defaultSampleSettings = settings;
                        importer.SaveAndReimport();
                    }
                }

                AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
                if (clip == null)
                    throw new FileNotFoundException($"Missing A_Paizuri SE clip at '{assetPath}'.");
                clips[i] = clip;
            }
            return clips;
        }

        /// <summary>
        /// Quantitatively verifies PaizuriMotionAudioController across:
        ///   - Asset completeness (17/17 clips, single AudioListener)
        ///   - Tab 3 Main x SE volume linkage + save/load/reset persistence
        ///   - 0 BPM full silence (zero triggers, slide off)
        ///   - All 5 scenes x 21 motions at 70 BPM (In + Out + Slide, Smash == 0)
        ///   - All 5 scenes x 21 motions at 120 BPM (Smash + Out + Slide, In == 0)
        /// </summary>
        private static bool VerifyPaizuriAudioRuntimeInScene(
            SettingsMenuController menuCtrl,
            Animator anim,
            GameObject characterGo)
        {
            if (menuCtrl == null || anim == null || characterGo == null || menuCtrl.Catalog == null)
                return false;

            var audioCtrl = characterGo.GetComponent<PaizuriMotionAudioController>();
            var advSettings = menuCtrl.AdvancedSettings ?? menuCtrl.GetComponent<AdvancedSettingsController>();
            if (audioCtrl == null || advSettings == null)
            {
                Debug.LogError("PAIZURI_SE_VERIFY: Missing PaizuriMotionAudioController or AdvancedSettingsController.");
                return false;
            }

            // 1. Asset & AudioListener audit
            bool clipsOk = audioCtrl.HasCompleteClipSet;
            AudioListener[] listeners = UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            int enabledListeners = 0;
            for (int i = 0; i < listeners.Length; i++)
                if (listeners[i] != null && listeners[i].enabled && listeners[i].gameObject.activeInHierarchy)
                    enabledListeners++;
            bool listenerOk = enabledListeners == 1;

            // 2. Tab 3 Main x SE volume linkage + save/load persistence (isolated temp file)
            string tempSavePath = Path.Combine(Path.GetTempPath(), $"milltina_paizuri_se_test_{Guid.NewGuid():N}.json");
            bool volumeLinkOk = false;
            try
            {
                advSettings.SetCustomSaveFilePathForTesting(tempSavePath);
                advSettings.ResetTab3SettingsToDefaults();
                audioCtrl.EvaluateStep(1f / 60f, allowAudioPlayback: false);
                bool defVolOk = Mathf.Abs(audioCtrl.EffectiveSeVolume01 - 0.56f) < 0.005f;

                advSettings.SetMainVolumePercent(50);
                advSettings.SetSeVolumePercent(40);
                audioCtrl.EvaluateStep(1f / 60f, allowAudioPlayback: false);
                bool midVolOk = Mathf.Abs(audioCtrl.EffectiveSeVolume01 - 0.20f) < 0.005f;

                advSettings.SelectSaveSlot(0);
                advSettings.RequestSaveSelectedSlot();

                advSettings.SetSeVolumePercent(0);
                audioCtrl.EvaluateStep(1f / 60f, allowAudioPlayback: false);
                bool muteVolOk = audioCtrl.EffectiveSeVolume01 < 0.0001f;

                advSettings.LoadSelectedSlot();
                audioCtrl.EvaluateStep(1f / 60f, allowAudioPlayback: false);
                bool reloadVolOk = Mathf.Abs(audioCtrl.EffectiveSeVolume01 - 0.20f) < 0.005f;

                advSettings.ResetTab3SettingsToDefaults();
                audioCtrl.EvaluateStep(1f / 60f, allowAudioPlayback: false);
                bool resetVolOk = Mathf.Abs(audioCtrl.EffectiveSeVolume01 - 0.56f) < 0.005f;

                volumeLinkOk = defVolOk && midVolOk && muteVolOk && reloadVolOk && resetVolOk;
                Debug.Log(
                    $"PAIZURI_SE_VOL_CHECK: ok={volumeLinkOk} def={defVolOk} mid={midVolOk} mute={muteVolOk} reload={reloadVolOk} reset={resetVolOk}");
            }
            finally
            {
                advSettings.SetCustomSaveFilePathForTesting(null);
                if (File.Exists(tempSavePath))
                {
                    try { File.Delete(tempSavePath); } catch { }
                }
            }

            // 3. Deterministic 60Hz frame-stepping across 0 BPM + all 21 states @ 70 BPM & 120 BPM
            var kneelCtrl = characterGo.GetComponent<KneelUprightPartnerController>();
            var kneel02Ctrl = characterGo.GetComponent<Kneel02PartnerController>();
            var seizaCtrl = characterGo.GetComponent<SeizaSupinePartnerController>();
            var forearmCtrl = characterGo.GetComponent<ForearmLegGrabPartnerController>();
            var allFoursCtrl = characterGo.GetComponent<AllFoursUpperBodyPostureController>();
            var supineCtrl = characterGo.GetComponent<SupineStraddlePartnerController>();
            var handRig = characterGo.GetComponent<SelfHandBreastRigController>();
            var softBody = characterGo.GetComponent<SoftBodyBreastController>();
            var gpz = characterGo.GetComponent<GPZOpenXRContactBridge>();
            var springBones = characterGo.GetComponentsInChildren<VRMSpringBone>(true);

            // Step only primary breast SpringBone (skip ~18 hair/ear/tail SpringBones that do not affect cleavage depth)
            var breastSpringBones = new List<VRMSpringBone>(2);
            var spBackups = new List<(VRMSpringBone sp, VRMSpringBone.SpringBoneUpdateType orig)>();
            foreach (var sp in springBones)
            {
                if (sp == null) continue;
                if (sp.m_comment != null && sp.m_comment.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    spBackups.Add((sp, sp.m_updateType));
                    sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    sp.Setup();
                    breastSpringBones.Add(sp);
                }
            }

            bool zeroBpmSilentOk = false;
            bool lowBpmSyncOk = false;
            int states70Passed = 0;
            int states120Passed = 0;
            int physicalStates70 = 0;
            int totalStates = 0;

            try
            {
                const float dt = 1f / 30f; // 30Hz deterministic audio-sync probe (fast & accurate for 0..140 BPM)
                void StepFullFrame()
                {
                    anim.Update(dt);
                    if (allFoursCtrl != null && allFoursCtrl.enabled) allFoursCtrl.StepAllFoursPosture();
                    if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(dt);
                    if (kneelCtrl != null && kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dt);
                    if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive) forearmCtrl.StepPreSoftBody();
                    if (supineCtrl != null && supineCtrl.enabled && supineCtrl.SupineStraddleActive) supineCtrl.StepPreSoftBody();
                    if (handRig != null) handRig.StepHandFit(dt);
                    foreach (var sp in breastSpringBones) if (sp != null && sp.enabled) sp.ManualUpdate(dt);
                    if (softBody != null) softBody.StepSoftBody(dt);
                    if (kneel02Ctrl != null && kneel02Ctrl.enabled && kneel02Ctrl.Kneel02PartnerActive) kneel02Ctrl.StepPostSoftBody();
                    if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                    audioCtrl.EvaluateStep(dt, allowAudioPlayback: false);
                }

                // 3a. 0 BPM silence check (Lap M2)
                menuCtrl.SelectScene(2, applyDefaultMotion: false);
                menuCtrl.SelectMotionSlot(1);
                menuCtrl.SetBpm(0f);
                audioCtrl.ResetDiagnosticsAndTracking(stopAudio: true);
                for (int f = 0; f < 25; f++)
                    StepFullFrame();
                zeroBpmSilentOk =
                    audioCtrl.InPlayCount == 0 &&
                    audioCtrl.OutPlayCount == 0 &&
                    audioCtrl.SmashPlayCount == 0 &&
                    !audioCtrl.IsSlideActive;

                // Verify in_01..05 leading silence offset detection (440..1010ms trimmed to 12ms pre-roll)
                float minInOffsetMs = float.MaxValue;
                float maxInOffsetMs = 0f;
                for (int c = 0; c < PaizuriInClipNames.Length; c++)
                {
                    AudioClip inClip = AssetDatabase.LoadAssetAtPath<AudioClip>($"{PaizuriAudioFolder}/{PaizuriInClipNames[c]}");
                    float ms = audioCtrl.ResolveClipStartOffsetSec(inClip) * 1000f;
                    if (ms < minInOffsetMs) minInOffsetMs = ms;
                    if (ms > maxInOffsetMs) maxInOffsetMs = ms;
                }
                bool inOnsetCompOk = minInOffsetMs >= 400f && maxInOffsetMs <= 1050f;

                // 3b. All 5 scenes x 21 motions at 70 BPM (In + Out) and 120 BPM (Smash + Out) + 30 BPM apex sync check
                SettingsUiSceneCatalog catalog = menuCtrl.Catalog;
                bool lowBpmApexOk = false;
                for (int s = 0; s < catalog.scenes.Length; s++)
                {
                    SettingsUiSceneCatalog.SceneEntry sceneEntry = catalog.scenes[s];
                    menuCtrl.SelectScene(s, applyDefaultMotion: false);

                    for (int m = 0; m < sceneEntry.motions.Length; m++)
                    {
                        totalStates++;
                        SettingsUiSceneCatalog.MotionEntry motionEntry = sceneEntry.motions[m];
                        menuCtrl.SelectMotionSlot(m);

                        // --- 70 BPM (< 100 BPM) ---
                        menuCtrl.SetBpm(70f);
                        // Brief settle so state transition & partner rig initialize cleanly
                        for (int w = 0; w < 6; w++) StepFullFrame();
                        audioCtrl.ResetDiagnosticsAndTracking(stopAudio: true);
                        for (int f = 0; f < 75; f++) // 2.50s (~2.9 strokes at 70 BPM)
                            StepFullFrame();

                        var motionMode = audioCtrl.ActiveMotionAudioMode;
                        bool slideOk70 = audioCtrl.EnableSlideLoop ? audioCtrl.IsSlideActive : !audioCtrl.IsSlideActive;
                        bool ok70;
                        if (motionMode == PaizuriMotionAudioController.MotionAudioMode.OutOnly)
                        {
                            ok70 =
                                audioCtrl.InPlayCount == 0 &&
                                audioCtrl.SmashPlayCount == 0 &&
                                audioCtrl.OutPlayCount >= 2 &&
                                slideOk70;
                        }
                        else if (motionMode == PaizuriMotionAudioController.MotionAudioMode.LateralTwist)
                        {
                            ok70 =
                                audioCtrl.LastTriggerMode == PaizuriMotionAudioController.TriggerSourceMode.PhysicalLateralTwist &&
                                audioCtrl.InPlayCount == 0 &&
                                audioCtrl.OutPlayCount >= 2 &&
                                audioCtrl.SmashPlayCount == 0 &&
                                audioCtrl.LastOutTriggerNorm >= 0.35f &&
                                audioCtrl.LastOutTriggerNorm <= 0.65f &&
                                slideOk70;
                        }
                        else
                        {
                            ok70 =
                                audioCtrl.InPlayCount >= 1 &&
                                audioCtrl.OutPlayCount >= 1 &&
                                audioCtrl.SmashPlayCount == 0 &&
                                slideOk70;
                        }
                        if (ok70) states70Passed++;
                        if (audioCtrl.LastTriggerMode == PaizuriMotionAudioController.TriggerSourceMode.PhysicalDepth ||
                            audioCtrl.LastTriggerMode == PaizuriMotionAudioController.TriggerSourceMode.PhysicalLateralTwist)
                            physicalStates70++;

                        int in70 = audioCtrl.InPlayCount;
                        int out70 = audioCtrl.OutPlayCount;
                        int smash70 = audioCtrl.SmashPlayCount;
                        float spanMm70 = audioCtrl.LastDepthSpanMeters * 1000f;
                        var mode70 = audioCtrl.LastTriggerMode;

                        // Low-speed 30 BPM apex-accuracy verification on Standard Lap M3 (s=2, m=2)
                        if (s == 2 && m == 2)
                        {
                            menuCtrl.SetBpm(30f);
                            audioCtrl.ResetDiagnosticsAndTracking(stopAudio: true);
                            for (int f = 0; f < 165; f++) // 5.50s (~2.75 full strokes at 30 BPM)
                                StepFullFrame();
                            lowBpmApexOk =
                                audioCtrl.LastTriggerMode == PaizuriMotionAudioController.TriggerSourceMode.PhysicalDepth &&
                                audioCtrl.InPlayCount >= 2 &&
                                audioCtrl.OutPlayCount >= 2 &&
                                audioCtrl.SmashPlayCount == 0 &&
                                audioCtrl.LastInTriggerNorm >= 0.85f &&
                                audioCtrl.LastOutTriggerNorm <= 0.15f;
                            Debug.Log(
                                $"PAIZURI_SE_LOWBPM_CHECK: apexOk={lowBpmApexOk}(mode={audioCtrl.LastTriggerMode},span={audioCtrl.LastDepthSpanMeters * 1000f:F1}mm,in={audioCtrl.InPlayCount},out={audioCtrl.OutPlayCount},inNorm={audioCtrl.LastInTriggerNorm:F3},outNorm={audioCtrl.LastOutTriggerNorm:F3}) " +
                                $"onsetCompOk={inOnsetCompOk}(inSkipMs=[{minInOffsetMs:F1},{maxInOffsetMs:F1}])");
                        }

                        // --- 120 BPM (>= 100 BPM) ---
                        menuCtrl.SetBpm(120f);
                        audioCtrl.ResetDiagnosticsAndTracking(stopAudio: true);
                        for (int f = 0; f < 48; f++) // 1.60s (~3.2 strokes at 120 BPM)
                            StepFullFrame();

                        bool slideOk120 = audioCtrl.EnableSlideLoop ? audioCtrl.IsSlideActive : !audioCtrl.IsSlideActive;
                        bool ok120;
                        if (motionMode == PaizuriMotionAudioController.MotionAudioMode.OutOnly)
                        {
                            ok120 =
                                audioCtrl.InPlayCount == 0 &&
                                audioCtrl.SmashPlayCount == 0 &&
                                audioCtrl.OutPlayCount >= 2 &&
                                slideOk120;
                        }
                        else if (motionMode == PaizuriMotionAudioController.MotionAudioMode.LateralTwist)
                        {
                            ok120 =
                                audioCtrl.LastTriggerMode == PaizuriMotionAudioController.TriggerSourceMode.PhysicalLateralTwist &&
                                audioCtrl.SmashPlayCount == 0 &&
                                audioCtrl.InPlayCount == 0 &&
                                audioCtrl.OutPlayCount >= 2 &&
                                slideOk120;
                        }
                        else
                        {
                            ok120 =
                                audioCtrl.SmashPlayCount >= 1 &&
                                audioCtrl.InPlayCount == 0 &&
                                audioCtrl.OutPlayCount >= 1 &&
                                slideOk120;
                        }
                        if (ok120) states120Passed++;

                        Debug.Log(
                            $"PAIZURI_SE_STATE: scene={sceneEntry.sceneId} slot={m}(M{motionEntry.motionIndex}) rule={motionMode} " +
                            $"70BPM(ok={ok70},mode={mode70},span={spanMm70:F1}mm,in={in70},out={out70},smash={smash70}) " +
                            $"120BPM(ok={ok120},in={audioCtrl.InPlayCount},out={audioCtrl.OutPlayCount},smash={audioCtrl.SmashPlayCount})");
                    }
                }
                lowBpmSyncOk = lowBpmApexOk && inOnsetCompOk;
            }
            finally
            {
                foreach (var b in spBackups)
                    if (b.sp != null) b.sp.m_updateType = b.orig;

                // Restore canonical default UI state (Lap M2 @ 70 BPM)
                menuCtrl.SetBpm(70f);
                menuCtrl.SelectScene(2, applyDefaultMotion: false);
                menuCtrl.SelectMotionSlot(1);
                audioCtrl.ResetDiagnosticsAndTracking(stopAudio: true);
            }

            bool allAudioOk =
                clipsOk &&
                listenerOk &&
                volumeLinkOk &&
                zeroBpmSilentOk &&
                lowBpmSyncOk &&
                totalStates == 21 &&
                states70Passed == 21 &&
                states120Passed == 21;

            Debug.Log(
                $"PAIZURI_SE_VERIFY_SUMMARY: ok={allAudioOk} clips={clipsOk}(17) listener={listenerOk}({enabledListeners}) " +
                $"slideEnabled={audioCtrl.EnableSlideLoop} volLink={volumeLinkOk} zeroBpmSilent={zeroBpmSilentOk} lowBpmSync={lowBpmSyncOk} " +
                $"states70={states70Passed}/{totalStates}(physical={physicalStates70}) states120={states120Passed}/{totalStates}");
            return allAudioOk;
        }

        /// <summary>
        /// Quantitatively verifies PlayableVoiceAndCountdownController + ClimaxCountdownHud across:
        ///   - Asset completeness (GPZ_Cum_01/02, 35 baked voice clips, ClimaxCountdownHud)
        ///   - Tab 3 Voice volume linkage (Main x Voice -> faceController.voiceAudioSource.volume)
        ///   - Normal / N_Normal 20..80s random playback & suppression during 0 BPM / transitions
        ///   - Change (manual) / Changed (auto) / N_Change (Kneel B manual + auto)
        ///   - Single-press 10s Countdown + exact 0.0s Climax alignment + Cum -> Finish -> Unlock -> 5s -> Continue
        ///   - Double-press Cum -> Outburst -> Unlock (Normal & NSeries)
        ///   - Control locking (SelectScene / SelectMotionSlot / SelectMotionSlotFromAutoTransition / SetBpm / SetBpmContinuous)
        /// </summary>
        private static bool VerifyVoiceAndCountdownRuntimeInScene(
            SettingsMenuController menuCtrl,
            GameObject characterGo)
        {
            if (menuCtrl == null || characterGo == null)
                return false;

            var voiceCtrl = characterGo.GetComponent<PlayableVoiceAndCountdownController>();
            var faceCtrl = characterGo.GetComponent<CharacterFaceExpressionController>()
                        ?? characterGo.GetComponentInChildren<CharacterFaceExpressionController>(true);
            var advSettings = menuCtrl.AdvancedSettings ?? menuCtrl.GetComponent<AdvancedSettingsController>();
            var hud = UnityEngine.Object.FindFirstObjectByType<ClimaxCountdownHud>(FindObjectsInactive.Include);

            if (voiceCtrl == null || faceCtrl == null || advSettings == null || hud == null)
            {
                Debug.LogError("VOICE_SEQ_VERIFY: Missing PlayableVoiceAndCountdownController, FaceController, AdvancedSettings, or ClimaxCountdownHud.");
                return false;
            }

            bool assetsOk = voiceCtrl.HasCompleteAssets;

            // 1. Tab 3 Voice volume linkage (Main x Voice)
            advSettings.ResetTab3SettingsToDefaults();
            voiceCtrl.StepSimulation(0.02f, virtualPlayback: true);
            bool defVoiceVolOk = Mathf.Abs(voiceCtrl.EffectiveVoiceVolume01 - 0.80f) < 0.005f;
            advSettings.SetMainVolumePercent(50);
            advSettings.SetVoiceVolumePercent(60);
            voiceCtrl.StepSimulation(0.02f, virtualPlayback: true);
            bool midVoiceVolOk = Mathf.Abs(voiceCtrl.EffectiveVoiceVolume01 - 0.30f) < 0.005f &&
                                 (faceCtrl.voiceAudioSource == null || Mathf.Abs(faceCtrl.voiceAudioSource.volume - 0.30f) < 0.005f);
            advSettings.SetVoiceVolumePercent(0);
            voiceCtrl.StepSimulation(0.02f, virtualPlayback: true);
            bool muteVoiceVolOk = voiceCtrl.EffectiveVoiceVolume01 < 0.0001f;
            advSettings.ResetTab3SettingsToDefaults();
            bool voiceVolLinkOk = defVoiceVolOk && midVoiceVolOk && muteVoiceVolOk;

            // 2. Normal voice 20..80s interval + 0 BPM suppression + Scene/Motion Change / Changed / N_Change routing
            menuCtrl.SetSequenceControlLocked(false);
            menuCtrl.SetManualControlLocked(false);
            menuCtrl.SelectScene(2, applyDefaultMotion: false); // Normal scene (Lap)
            menuCtrl.SelectMotionSlot(1);
            menuCtrl.SetBpm(70f);
            voiceCtrl.ResetDiagnosticsAndState(deterministicSeed: 42);
            faceCtrl.StopVoice();

            bool intervalRangeOk = voiceCtrl.NormalIntervalRemainingSec >= 20f && voiceCtrl.NormalIntervalRemainingSec <= 80f;

            // At 0 BPM, neither Normal nor Idling may fire even after 90s
            menuCtrl.SetBpm(0f);
            for (int i = 0; i < 90; i++) voiceCtrl.StepSimulation(1.0f, virtualPlayback: true);
            bool normalZeroBpmSilentOk = voiceCtrl.NormalPlayCount == 0 && voiceCtrl.IdlingPlayCount == 0;

            // At 70 BPM, Normal fires within 85s (Idling plays in between without delaying Normal!)
            menuCtrl.SetBpm(70f);
            for (int i = 0; i < 85; i++) voiceCtrl.StepSimulation(1.0f, virtualPlayback: true);
            bool normalFiredOk = voiceCtrl.NormalPlayCount >= 1 && voiceCtrl.LastPlayedNonIdlingVoiceCategory == VoiceCategory.Normal;
            faceCtrl.StopVoice();

            // Manual motion select in Normal scene -> Change
            menuCtrl.SelectMotionSlot(2);
            bool manualChangeOk = voiceCtrl.ChangePlayCount >= 1 && voiceCtrl.LastPlayedVoiceCategory == VoiceCategory.Change;

            // Auto-transition motion select in Normal scene -> Changed
            menuCtrl.SelectMotionSlotFromAutoTransition(3);
            bool autoChangedOk = voiceCtrl.ChangedPlayCount >= 1 && voiceCtrl.LastPlayedVoiceCategory == VoiceCategory.Changed;

            // Scene switch to Normal scene (Kneel) -> Change
            int chgBeforeSceneNormal = voiceCtrl.ChangePlayCount;
            menuCtrl.SelectScene(0, applyDefaultMotion: false);
            bool sceneSwitchNormalChangeOk =
                voiceCtrl.ChangePlayCount > chgBeforeSceneNormal &&
                voiceCtrl.LastPlayedVoiceCategory == VoiceCategory.Change;

            // Scene switch to Kneel B (NSeries) -> N_Change; manual & auto motion -> N_Change; Normal timer -> N_Normal
            int chgBeforeSceneN = voiceCtrl.ChangePlayCount;
            menuCtrl.SelectScene(1, applyDefaultMotion: false);
            bool sceneSwitchNChangeOk =
                voiceCtrl.ChangePlayCount > chgBeforeSceneN &&
                voiceCtrl.LastPlayedVoiceCategory == VoiceCategory.N_Change;

            voiceCtrl.ResetDiagnosticsAndState(deterministicSeed: 99);
            faceCtrl.StopVoice();
            menuCtrl.SelectMotionSlot(1);
            bool nManualChangeOk = voiceCtrl.LastPlayedVoiceCategory == VoiceCategory.N_Change;
            menuCtrl.SelectMotionSlotFromAutoTransition(0);
            bool nAutoChangeOk = voiceCtrl.LastPlayedVoiceCategory == VoiceCategory.N_Change;
            faceCtrl.StopVoice();
            for (int i = 0; i < 85; i++) voiceCtrl.StepSimulation(1.0f, virtualPlayback: true);
            bool nNormalFiredOk = voiceCtrl.NormalPlayCount >= 1 && voiceCtrl.LastPlayedNonIdlingVoiceCategory == VoiceCategory.N_Normal;
            bool changeAndNormalOk = intervalRangeOk && normalZeroBpmSilentOk && normalFiredOk &&
                                     manualChangeOk && autoChangedOk && sceneSwitchNormalChangeOk &&
                                     sceneSwitchNChangeOk && nManualChangeOk && nAutoChangeOk && nNormalFiredOk;

            // 2c. Sequential Idling (Normal) & N_Idling (NSeries) synced strictly to round-trip motion cycle start
            bool idlingSequentialOk = false;
            string idlingOrderSummary = "";
            string nIdlingOrderSummary = "";
            {
                var anim = menuCtrl.TargetAnimator;

                // --- Normal Scene (Scene_Lap M1 @ 47 BPM -> 1.277s/stroke > max idling duration 1.07s, non-divisor of 60Hz) ---
                menuCtrl.SelectScene(2, applyDefaultMotion: false);
                menuCtrl.SelectMotionSlot(0);
                menuCtrl.SetBpm(47f);
                if (anim != null) anim.Update(0f);
                float startNormNormal = anim != null ? anim.GetCurrentAnimatorStateInfo(0).normalizedTime : 0f;
                voiceCtrl.ResetDiagnosticsAndState(deterministicSeed: 701);
                faceCtrl.StopVoice();

                var normalIdlingSeq = new List<string>(6);
                float normalMaxTriggerPhaseErr = 0f;
                int prevIdlingCnt = 0;
                const float simDt = 1f / 60f;
                for (int f = 0; f < 420 && normalIdlingSeq.Count < 4; f++) // up to 7.0s (4+ full cycles at 47 BPM)
                {
                    if (anim != null) anim.Update(simDt);
                    voiceCtrl.StepSimulation(simDt, virtualPlayback: true);
                    if (voiceCtrl.IdlingPlayCount > prevIdlingCnt)
                    {
                        prevIdlingCnt = voiceCtrl.IdlingPlayCount;
                        normalIdlingSeq.Add(voiceCtrl.LastPlayedIdlingClipId);
                        float ph = menuCtrl.CaptureCurrentCyclePhase01();
                        float phErr = Mathf.Min(ph, 1f - ph);
                        normalMaxTriggerPhaseErr = Mathf.Max(normalMaxTriggerPhaseErr, phErr);
                    }
                }
                float normalAnimNormDelta = anim != null ? (anim.GetCurrentAnimatorStateInfo(0).normalizedTime - startNormNormal) : 0f;
                idlingOrderSummary = string.Join("->", normalIdlingSeq);
                bool normalSeqMatch = normalIdlingSeq.Count == 4 &&
                                      normalIdlingSeq[0] == "idling_1" &&
                                      normalIdlingSeq[1] == "idling_2" &&
                                      normalIdlingSeq[2] == "idling_3" &&
                                      normalIdlingSeq[3] == "idling_1" &&
                                      normalAnimNormDelta > 0.5f &&
                                      normalMaxTriggerPhaseErr <= 0.05f;

                // Verify Idling NEVER interrupts or plays while another voice (normal_1) is speaking
                faceCtrl.StartVirtualClip("normal_1");
                int idlingBeforeOther = voiceCtrl.IdlingPlayCount;
                for (int f = 0; f < 180 && faceCtrl.IsSpeaking; f++) // 3.0s (> 2 cycles at 45 BPM)
                {
                    if (anim != null) anim.Update(simDt);
                    voiceCtrl.StepSimulation(simDt, virtualPlayback: true);
                }
                bool normalSuppressedDuringOtherOk = voiceCtrl.IdlingPlayCount == idlingBeforeOther;
                faceCtrl.StopVoice();

                // --- N-Series Scene (Scene_Kneel_NSeries M1 @ 47 BPM -> 1.277s/stroke > max n_idling duration 0.93s) ---
                menuCtrl.SelectScene(1, applyDefaultMotion: false);
                menuCtrl.SelectMotionSlot(0);
                menuCtrl.SetBpm(47f);
                if (anim != null)
                {
                    for (int w = 0; w < 20; w++) anim.Update(simDt);
                }
                float startNormN = anim != null ? anim.GetCurrentAnimatorStateInfo(0).normalizedTime : 0f;
                voiceCtrl.ResetDiagnosticsAndState(deterministicSeed: 702);
                faceCtrl.StopVoice();

                var nIdlingSeq = new List<string>(6);
                float nMaxTriggerPhaseErr = 0f;
                int prevNIdlingCnt = 0;
                for (int f = 0; f < 420 && nIdlingSeq.Count < 4; f++)
                {
                    if (anim != null) anim.Update(simDt);
                    voiceCtrl.StepSimulation(simDt, virtualPlayback: true);
                    if (voiceCtrl.IdlingPlayCount > prevNIdlingCnt)
                    {
                        prevNIdlingCnt = voiceCtrl.IdlingPlayCount;
                        nIdlingSeq.Add(voiceCtrl.LastPlayedIdlingClipId);
                        float ph = menuCtrl.CaptureCurrentCyclePhase01();
                        float phErr = Mathf.Min(ph, 1f - ph);
                        nMaxTriggerPhaseErr = Mathf.Max(nMaxTriggerPhaseErr, phErr);
                    }
                }
                float nAnimNormDelta = anim != null ? (anim.GetCurrentAnimatorStateInfo(0).normalizedTime - startNormN) : 0f;
                nIdlingOrderSummary = string.Join("->", nIdlingSeq);
                bool nSeqMatch = nIdlingSeq.Count == 4 &&
                                 nIdlingSeq[0] == "n_idling_1" &&
                                 nIdlingSeq[1] == "n_idling_2" &&
                                 nIdlingSeq[2] == "n_idling_3" &&
                                 nIdlingSeq[3] == "n_idling_1" &&
                                 nAnimNormDelta > 0.5f &&
                                 nMaxTriggerPhaseErr <= 0.05f;

                // Verify N_Idling NEVER interrupts or plays while n_normal_1 is speaking
                faceCtrl.StartVirtualClip("n_normal_1");
                int nIdlingBeforeOther = voiceCtrl.IdlingPlayCount;
                for (int f = 0; f < 180 && faceCtrl.IsSpeaking; f++)
                {
                    if (anim != null) anim.Update(simDt);
                    voiceCtrl.StepSimulation(simDt, virtualPlayback: true);
                }
                bool nSuppressedDuringOtherOk = voiceCtrl.IdlingPlayCount == nIdlingBeforeOther;
                faceCtrl.StopVoice();

                idlingSequentialOk = normalSeqMatch && normalSuppressedDuringOtherOk && nSeqMatch && nSuppressedDuringOtherOk;
                Debug.Log($"VOICE_IDLING_VERIFY: ok={idlingSequentialOk} normSeq=[{idlingOrderSummary}](ok={normalSeqMatch},animDelta={normalAnimNormDelta:F2},phaseErr={normalMaxTriggerPhaseErr:F3},suppress={normalSuppressedDuringOtherOk}) nSeq=[{nIdlingOrderSummary}](ok={nSeqMatch},animDelta={nAnimNormDelta:F2},phaseErr={nMaxTriggerPhaseErr:F3},suppress={nSuppressedDuringOtherOk})");

                // Restore Normal scene & 70 BPM for subsequent checks
                menuCtrl.SelectScene(2, applyDefaultMotion: false);
                menuCtrl.SelectMotionSlot(1);
                menuCtrl.SetBpm(70f);
                faceCtrl.StopVoice();
            }

            // 2b. PC Left-Click menu-open suppression check
            var inputPlace = menuCtrl.GetComponent<SettingsMenuInputAndPlacement>();
            bool pcLeftClickMenuGuardOk = true;
            if (inputPlace != null)
            {
                bool prevMenuOpen = inputPlace.IsOpen;
                voiceCtrl.ResetDiagnosticsAndState(deterministicSeed: 101);
                inputPlace.SetMenuOpen(true, reposition: false);
                bool blockedWhenOpen = !voiceCtrl.HandlePcLeftClickInput(virtualPlayback: true);
                inputPlace.SetMenuOpen(false, reposition: false);
                bool allowedWhenClosed = voiceCtrl.HandlePcLeftClickInput(virtualPlayback: true);
                voiceCtrl.ResetDiagnosticsAndState(deterministicSeed: 101);
                inputPlace.SetMenuOpen(prevMenuOpen, reposition: false);
                pcLeftClickMenuGuardOk = blockedWhenOpen && allowedWhenClosed;
            }

            // 3. Single-Press 10s Top-Center Countdown -> Aligned Climax -> Cum -> 30 BPM 8s + Finish -> Dual Unlock -> 8s -> Continue (Normal scene)
            menuCtrl.SelectScene(2, applyDefaultMotion: false); // Lap (Normal)
            menuCtrl.SelectMotionSlot(2);
            menuCtrl.SetBpm(70f);
            voiceCtrl.ResetDiagnosticsAndState(deterministicSeed: 123);
            faceCtrl.StopVoice();

            voiceCtrl.NotifyTriggerInputPress(virtualPlayback: true);
            // Step past 0.28s double-tap window -> enters CountdownClimax
            for (int i = 0; i < 8; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
            bool hudTopCenterOk = hud.IsTopCenterAnchored;
            bool hudVrOverlayOk = hud.HasVrOverlayAlwaysOnTop;
            bool singleEnteredCountdownOk =
                voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.CountdownClimax &&
                menuCtrl.IsSequenceControlLocked &&
                hud.IsVisible &&
                hudTopCenterOk &&
                hudVrOverlayOk &&
                hud.CurrentDisplayedNumber == 10 &&
                hud.CurrentFillAmount > 0.90f;

            // Verify ALL motion/scene/BPM controls are blocked while locked
            int lockedSceneBefore = menuCtrl.ActiveSceneIndex;
            int lockedSlotBefore = menuCtrl.ActiveMotionSlotIndex;
            float lockedBpmBefore = menuCtrl.CurrentBpm;
            menuCtrl.SelectScene(0, applyDefaultMotion: true);
            menuCtrl.SelectMotionSlot(0);
            menuCtrl.SelectMotionSlotFromAutoTransition(0);
            menuCtrl.SetBpm(120f);
            menuCtrl.SetBpmContinuous(130f, fromAutoTransition: true);
            bool lockBlocksAllOk =
                menuCtrl.ActiveSceneIndex == lockedSceneBefore &&
                menuCtrl.ActiveMotionSlotIndex == lockedSlotBefore &&
                Mathf.Abs(menuCtrl.CurrentBpm - lockedBpmBefore) < 0.01f;

            // Step through 10s countdown at 0.05s steps; track climax start & countdown=0 alignment
            float climaxStartAtRemaining = -1f;
            float climaxDuration = 0f;
            bool hudVanishedAtZero = false;
            bool cumStartedAtZero = false;
            for (int i = 0; i < 240; i++) // up to 12s
            {
                bool wasStarted = voiceCtrl.ClimaxVoiceStarted;
                voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
                if (!wasStarted && voiceCtrl.ClimaxVoiceStarted && faceCtrl.ActiveClip != null)
                {
                    climaxStartAtRemaining = voiceCtrl.CountdownRemainingSec;
                    climaxDuration = faceCtrl.ActiveClip.durationSec;
                }
                if (voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.CumBeforeFinish)
                {
                    hudVanishedAtZero = !hud.IsVisible && hud.CurrentFillAmount <= 0.001f;
                    // Cum starts at t=0 while Finish is delayed by 1.0s; BPM stays pre-sequence (70 BPM) until Cum ends
                    cumStartedAtZero =
                        voiceCtrl.CumPlayCount == 1 &&
                        voiceCtrl.FinishPlayCount == 0 &&
                        voiceCtrl.HasPendingDelayedVoice &&
                        Mathf.Abs(menuCtrl.CurrentBpm - 70f) < 0.5f;
                    break;
                }
            }
            bool climaxAlignedToZeroOk =
                climaxStartAtRemaining > 0f &&
                Mathf.Abs(climaxStartAtRemaining - climaxDuration) <= 0.15f &&
                hudVanishedAtZero &&
                cumStartedAtZero;

            // Verify Finish voice fires 1.0s after Cum SE (silent at 0.90s, fired by 1.05s)
            for (int i = 0; i < 18; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true); // 0.90s
            bool finishNotEarlyOk = voiceCtrl.FinishPlayCount == 0 && voiceCtrl.HasPendingDelayedVoice;
            for (int i = 0; i < 3; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true); // 1.05s
            bool finishDelayed1sOk =
                finishNotEarlyOk &&
                voiceCtrl.FinishPlayCount == 1 &&
                !voiceCtrl.HasPendingDelayedVoice &&
                voiceCtrl.LastPlayedVoiceCategory == VoiceCategory.Finish;

            // Step through remaining Cum -> PlayingFinish (must drop to 30 BPM & stay locked!)
            bool finishStartedOk = false;
            bool slow30BpmDuringFinishOk = false;
            for (int i = 0; i < 120; i++) // up to 6s
            {
                voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
                if (voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.PlayingFinish)
                {
                    finishStartedOk = finishDelayed1sOk && voiceCtrl.FinishPlayCount == 1 && voiceCtrl.LastPlayedVoiceCategory == VoiceCategory.Finish;
                    slow30BpmDuringFinishOk =
                        menuCtrl.IsSequenceControlLocked &&
                        Mathf.Abs(menuCtrl.CurrentBpm - 30f) < 0.1f &&
                        voiceCtrl.PostCumSlowRemainingSec > 7.5f;
                    break;
                }
            }

            // Step through Finish + 8s 30 BPM slowdown -> WaitingForContinue (must unlock >= 8.0s AND drop to 0 BPM during wait!)
            float finishElapsedSec = 0f;
            bool unlockedAfterFinishAndSlowOk = false;
            for (int i = 0; i < 320; i++) // up to 16s
            {
                voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
                finishElapsedSec += 0.05f;
                if (voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.WaitingForContinue)
                {
                    unlockedAfterFinishAndSlowOk =
                        !menuCtrl.IsSequenceControlLocked &&
                        finishElapsedSec >= 7.95f &&
                        Mathf.Abs(menuCtrl.CurrentBpm - 0f) < 0.1f;
                    break;
                }
            }

            // Verify Continue plays 8.0s after unlock (holding 0 BPM during wait, restoring 70 BPM when Continue plays)
            int normalBeforeContinueWait = voiceCtrl.NormalPlayCount;
            for (int i = 0; i < 150; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true); // 7.5s
            bool continueNotEarlyOk =
                voiceCtrl.ContinuePlayCount == 0 &&
                voiceCtrl.NormalPlayCount == normalBeforeContinueWait &&
                Mathf.Abs(menuCtrl.CurrentBpm - 0f) < 0.1f;
            for (int i = 0; i < 20; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true); // +1.0s (8.5s total)
            bool continueFiredAt8sOk =
                voiceCtrl.ContinuePlayCount == 1 &&
                voiceCtrl.LastPlayedVoiceCategory == VoiceCategory.Continue &&
                voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.PlayingContinue &&
                Mathf.Abs(menuCtrl.CurrentBpm - 70f) < 0.5f;

            // Step through Continue playback -> returns to Idle & resets ExcitedFlag=false (DefaultIdle)
            bool returnedToIdleAfterContinueOk = false;
            for (int i = 0; i < 240; i++) // up to 12s (continue clips are 7.37..8.75s)
            {
                voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
                if (voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.Idle)
                {
                    voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
                    returnedToIdleAfterContinueOk =
                        !faceCtrl.ExcitedFlag &&
                        faceCtrl.ActivePresetId == CharacterVoiceExpressionLibrary.PresetDefaultIdle;
                    break;
                }
            }

            // Verify changing speed during the 8s 0-BPM Continue interval IS allowed, CANCELS Continue (keeping new BPM), and returns to Idle expression!
            voiceCtrl.ResetDiagnosticsAndState(deterministicSeed: 321);
            faceCtrl.StopVoice();
            voiceCtrl.TriggerSinglePressClimax(virtualPlayback: true);
            for (int i = 0; i < 620; i++)
            {
                voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
                if (voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.WaitingForContinue)
                    break;
            }
            bool enteredSecondContinueWait =
                voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.WaitingForContinue &&
                Mathf.Abs(menuCtrl.CurrentBpm - 0f) < 0.1f;
            menuCtrl.SetBpm(95f); // User changes speed during 8s interval
            bool speedAllowedInWait = Mathf.Abs(menuCtrl.CurrentBpm - 95f) < 0.5f;
            bool canceledImmediately = voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.Idle && !faceCtrl.ExcitedFlag;
            for (int i = 0; i < 180; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true); // 9.0s
            bool continueCancelOnBpmOk = enteredSecondContinueWait && speedAllowedInWait && canceledImmediately && voiceCtrl.ContinuePlayCount == 0;
            menuCtrl.SetBpm(70f);

            bool singlePressNormalOk =
                singleEnteredCountdownOk && lockBlocksAllOk && climaxAlignedToZeroOk &&
                finishStartedOk && slow30BpmDuringFinishOk && unlockedAfterFinishAndSlowOk &&
                continueNotEarlyOk && continueFiredAt8sOk && returnedToIdleAfterContinueOk && continueCancelOnBpmOk;

            // 4. Double-Press Cum -> 30 BPM 8s + Outburst -> Dual Unlock -> 0 BPM 8s -> Continue (Normal scene)
            voiceCtrl.ResetDiagnosticsAndState(deterministicSeed: 456);
            faceCtrl.StopVoice();
            voiceCtrl.NotifyTriggerInputPress(virtualPlayback: true);
            voiceCtrl.StepSimulation(0.10f, virtualPlayback: true);
            voiceCtrl.NotifyTriggerInputPress(virtualPlayback: true);
            bool doubleEnteredCumOk =
                voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.CumBeforeOutburst &&
                menuCtrl.IsSequenceControlLocked &&
                !hud.IsVisible &&
                voiceCtrl.CumPlayCount == 1 &&
                voiceCtrl.OutburstPlayCount == 0 &&
                voiceCtrl.HasPendingDelayedVoice &&
                Mathf.Abs(menuCtrl.CurrentBpm - 70f) < 0.5f;

            // Verify Outburst fires 1.0s after Cum SE (silent at 0.90s, fired by 1.05s)
            for (int i = 0; i < 18; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true); // 0.90s
            bool outburstNotEarlyOk = voiceCtrl.OutburstPlayCount == 0 && voiceCtrl.HasPendingDelayedVoice;
            for (int i = 0; i < 3; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true); // 1.05s
            bool outburstDelayed1sOk =
                outburstNotEarlyOk &&
                voiceCtrl.OutburstPlayCount == 1 &&
                !voiceCtrl.HasPendingDelayedVoice &&
                voiceCtrl.LastPlayedVoiceCategory == VoiceCategory.Outburst;

            bool outburstStartedOk = false;
            bool outburstSlow30Ok = false;
            float outburstPostCumElapsed = 0f;
            bool unlockedAfterOutburstAndSlowOk = false;
            for (int i = 0; i < 320; i++) // up to 16s
            {
                voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
                if (!outburstStartedOk && voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.PlayingOutburst)
                {
                    outburstStartedOk = outburstDelayed1sOk && voiceCtrl.OutburstPlayCount == 1 && voiceCtrl.LastPlayedVoiceCategory == VoiceCategory.Outburst && menuCtrl.IsSequenceControlLocked;
                    outburstSlow30Ok = Mathf.Abs(menuCtrl.CurrentBpm - 30f) < 0.1f;
                }
                else if (outburstStartedOk)
                {
                    outburstPostCumElapsed += 0.05f;
                    if (voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.WaitingForContinue)
                    {
                        unlockedAfterOutburstAndSlowOk =
                            !menuCtrl.IsSequenceControlLocked &&
                            outburstPostCumElapsed >= 7.95f &&
                            Mathf.Abs(menuCtrl.CurrentBpm - 0f) < 0.1f;
                        break;
                    }
                }
            }
            for (int i = 0; i < 150; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true); // 7.5s at 0 BPM
            bool outburstContNotEarlyOk = voiceCtrl.ContinuePlayCount == 0 && Mathf.Abs(menuCtrl.CurrentBpm - 0f) < 0.1f;
            for (int i = 0; i < 20; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true); // +1.0s (8.5s total)
            bool outburstContFiredAt8sOk =
                voiceCtrl.ContinuePlayCount == 1 &&
                voiceCtrl.LastPlayedVoiceCategory == VoiceCategory.Continue &&
                voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.PlayingContinue &&
                Mathf.Abs(menuCtrl.CurrentBpm - 70f) < 0.5f;

            bool outburstReturnedIdleOk = false;
            for (int i = 0; i < 240; i++)
            {
                voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
                if (voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.Idle)
                {
                    voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
                    outburstReturnedIdleOk =
                        !faceCtrl.ExcitedFlag &&
                        faceCtrl.ActivePresetId == CharacterVoiceExpressionLibrary.PresetDefaultIdle;
                    break;
                }
            }

            // Verify motion switch during Outburst's 8s 0-BPM Continue wait cancels Continue, restores 70 BPM, and resets ExcitedFlag
            voiceCtrl.ResetDiagnosticsAndState(deterministicSeed: 654);
            faceCtrl.StopVoice();
            voiceCtrl.TriggerDoublePressOutburst(virtualPlayback: true);
            for (int i = 0; i < 360; i++)
            {
                voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
                if (voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.WaitingForContinue)
                    break;
            }
            bool outburstWaitEntered = voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.WaitingForContinue;
            menuCtrl.SelectMotionSlot(3);
            bool outburstCancelOnMotionOk =
                outburstWaitEntered &&
                voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.Idle &&
                !faceCtrl.ExcitedFlag &&
                Mathf.Abs(menuCtrl.CurrentBpm - 70f) < 0.5f;
            for (int i = 0; i < 180; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
            outburstCancelOnMotionOk = outburstCancelOnMotionOk && voiceCtrl.ContinuePlayCount == 0;

            bool doublePressNormalOk =
                doubleEnteredCumOk && outburstStartedOk && outburstSlow30Ok &&
                unlockedAfterOutburstAndSlowOk && outburstContNotEarlyOk &&
                outburstContFiredAt8sOk && outburstReturnedIdleOk && outburstCancelOnMotionOk;

            // 5. Double-Press in Kneel B (NSeries) -> Cum -> 30 BPM 8s + N_Outburst -> Dual Unlock -> 0 BPM 8s -> Restore 80 BPM & N_Base
            menuCtrl.SelectScene(1, applyDefaultMotion: false);
            menuCtrl.SetBpm(80f);
            voiceCtrl.ResetDiagnosticsAndState(deterministicSeed: 789);
            faceCtrl.StopVoice();
            voiceCtrl.TriggerDoublePressOutburst(virtualPlayback: true);
            bool nCumAtZeroOk =
                voiceCtrl.CumPlayCount == 1 &&
                voiceCtrl.OutburstPlayCount == 0 &&
                voiceCtrl.HasPendingDelayedVoice &&
                Mathf.Abs(menuCtrl.CurrentBpm - 80f) < 0.5f;
            for (int i = 0; i < 18; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true); // 0.90s
            bool nOutburstNotEarlyOk = voiceCtrl.OutburstPlayCount == 0 && voiceCtrl.HasPendingDelayedVoice;
            for (int i = 0; i < 3; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true); // 1.05s
            bool nDelayedOutburstOk =
                nCumAtZeroOk &&
                nOutburstNotEarlyOk &&
                voiceCtrl.OutburstPlayCount == 1 &&
                !voiceCtrl.HasPendingDelayedVoice &&
                voiceCtrl.LastPlayedVoiceCategory == VoiceCategory.N_Outburst;
            bool nOutburstOk = false;
            float nPostCumElapsed = 0f;
            bool nUnlockedToZeroBpmOk = false;
            for (int i = 0; i < 320; i++)
            {
                voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
                if (!nOutburstOk && voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.PlayingOutburst)
                    nOutburstOk = nDelayedOutburstOk && Mathf.Abs(menuCtrl.CurrentBpm - 30f) < 0.1f;
                else if (nOutburstOk)
                {
                    nPostCumElapsed += 0.05f;
                    if (voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.WaitingForContinue)
                    {
                        nUnlockedToZeroBpmOk =
                            !menuCtrl.IsSequenceControlLocked &&
                            nPostCumElapsed >= 7.95f &&
                            Mathf.Abs(menuCtrl.CurrentBpm - 0f) < 0.1f;
                        break;
                    }
                }
            }
            for (int i = 0; i < 150; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true); // 7.5s at 0 BPM
            bool nZeroHeld75Ok = voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.WaitingForContinue && Mathf.Abs(menuCtrl.CurrentBpm - 0f) < 0.1f;
            for (int i = 0; i < 20; i++) voiceCtrl.StepSimulation(0.05f, virtualPlayback: true); // +1.0s (8.5s total)
            voiceCtrl.StepSimulation(0.05f, virtualPlayback: true);
            bool nReturnedBaseAfter8sOk =
                voiceCtrl.Phase == PlayableVoiceAndCountdownController.SequencePhase.Idle &&
                Mathf.Abs(menuCtrl.CurrentBpm - 80f) < 0.5f &&
                !faceCtrl.ExcitedFlag &&
                faceCtrl.ActivePresetId == CharacterVoiceExpressionLibrary.PresetNBase;
            bool nSeriesDoubleOk = nOutburstOk && nUnlockedToZeroBpmOk && nZeroHeld75Ok && nReturnedBaseAfter8sOk;

            // 6. PC Spacebar long-press camera reset check on DesktopOrbitCameraRig
            var orbitRig = UnityEngine.Object.FindFirstObjectByType<DesktopOrbitCameraRig>(FindObjectsInactive.Include);
            bool spaceCamResetOk = false;
            if (orbitRig != null)
            {
                orbitRig.SetFirstPersonOffsetsForTesting(24f, 12f, new Vector3(0.35f, 0.15f, -0.25f));
                orbitRig.StepSpaceLongPress(false, 0.05f);
                bool shortPressNoReset = !orbitRig.StepSpaceLongPress(true, 0.20f) && Mathf.Abs(orbitRig.CurrentFirstPersonYawOffsetDeg) > 10f;
                bool longPressReset = orbitRig.StepSpaceLongPress(true, 0.30f) &&
                                      Mathf.Abs(orbitRig.CurrentFirstPersonYawOffsetDeg) < 0.01f &&
                                      orbitRig.CurrentFirstPersonPosOffset.sqrMagnitude < 1e-6f;
                orbitRig.StepSpaceLongPress(false, 0.05f);
                spaceCamResetOk = shortPressNoReset && longPressReset;
            }

            // Restore clean canonical state
            voiceCtrl.ResetDiagnosticsAndState(deterministicSeed: 20261225);
            faceCtrl.StopVoice();
            menuCtrl.SetSequenceControlLocked(false);
            menuCtrl.SetBpm(70f);
            menuCtrl.SelectScene(2, applyDefaultMotion: false);
            menuCtrl.SelectMotionSlot(1);
            faceCtrl.StopVoice();

            bool allVoiceSeqOk =
                assetsOk &&
                voiceVolLinkOk &&
                changeAndNormalOk &&
                idlingSequentialOk &&
                pcLeftClickMenuGuardOk &&
                singlePressNormalOk &&
                doublePressNormalOk &&
                nSeriesDoubleOk &&
                spaceCamResetOk;

            Debug.Log(
                $"VOICE_SEQ_VERIFY_SUMMARY: ok={allVoiceSeqOk} assets={assetsOk}(cum={voiceCtrl.CumClipCount}) " +
                $"voiceVolLink={voiceVolLinkOk} pcLeftGuard={pcLeftClickMenuGuardOk} topHud={hudTopCenterOk} vrHudOverlay={hudVrOverlayOk} spaceCamReset={spaceCamResetOk} " +
                $"changeAndNormal={changeAndNormalOk}(scNorm={sceneSwitchNormalChangeOk},scN={sceneSwitchNChangeOk}) " +
                $"idlingSeq={idlingSequentialOk}(norm={idlingOrderSummary},n={nIdlingOrderSummary}) " +
                $"singlePress={singlePressNormalOk}(alignErr={Mathf.Abs(climaxStartAtRemaining - climaxDuration):F3}s,delay1s={finishDelayed1sOk},slow30={slow30BpmDuringFinishOk},unlockT={finishElapsedSec:F1}s,cont8s={continueFiredAt8sOk},cancel={continueCancelOnBpmOk}) " +
                $"doublePress={doublePressNormalOk}(delay1s={outburstDelayed1sOk},t={outburstPostCumElapsed:F1}s) nSeriesDouble={nSeriesDoubleOk}(delay1s={nDelayedOutburstOk},t={nPostCumElapsed:F1}s)");

            return allVoiceSeqOk;
        }

        /// <summary>
        /// Targeted batch updater: imports Assets/Audio/SE/Cum/cum_1..3.wav, wires them into
        /// PlayableVoiceAndCountdownController in MilltinaPlayableScene.unity, saves the scene,
        /// and verifies 3-clip non-repeating random selection + full Voice/Countdown sequence checks.
        /// </summary>
        public static void UpdateCumAudioAndVerifyBatch()
        {
            try
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                    DefaultPlayableScenePath,
                    UnityEditor.SceneManagement.OpenSceneMode.Single);

                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var voiceCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableVoiceAndCountdownController>(FindObjectsInactive.Include);
                if (menuCtrl == null || voiceCtrl == null)
                    throw new InvalidOperationException("SettingsMenuController or PlayableVoiceAndCountdownController not found.");

                AudioClip[] cumClips = LoadAndConfigureClipsFromFolder(PaizuriCumAudioFolder, PaizuriCumClipNames, isLoop: false);
                voiceCtrl.EditorAssignCumClips(cumClips);
                EditorUtility.SetDirty(voiceCtrl);

                var hud = UnityEngine.Object.FindFirstObjectByType<ClimaxCountdownHud>(FindObjectsInactive.Include);
                if (hud != null)
                {
                    Camera mainCam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>(FindObjectsInactive.Include);
                    TMP_FontAsset boldFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/UI/Fonts/NotoSansJP-Bold SDF.asset");
                    Material vrGraphicOverlayMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/UI/Materials/SettingsMenu_VrOverlayDefault.mat");
                    Material vrTmpOverlayMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/UI/Materials/NotoSansJP-Bold_SDF_VrOverlay.mat");
                    hud.EditorBindReferences(mainCam, boldFont, vrGraphicOverlayMat, vrTmpOverlayMat);
                    EditorUtility.SetDirty(hud);
                }

                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
                if (!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, DefaultPlayableScenePath))
                    throw new IOException($"Failed to save '{DefaultPlayableScenePath}'.");

                // Verify random selection hits all 3 clips with zero consecutive duplicates across 24 double-press triggers
                menuCtrl.InitializeState();
                var faceCtrl = voiceCtrl.GetComponent<CharacterFaceExpressionController>()
                            ?? voiceCtrl.GetComponentInChildren<CharacterFaceExpressionController>(true);
                var seenCumNames = new HashSet<string>();
                string prevCum = "";
                bool noConsecDup = true;
                voiceCtrl.ResetDiagnosticsAndState(deterministicSeed: 20261226);
                if (faceCtrl != null) faceCtrl.StopVoice();
                menuCtrl.SetSequenceControlLocked(false);
                menuCtrl.SelectScene(2, applyDefaultMotion: false);
                menuCtrl.SetBpm(70f);
                for (int i = 0; i < 24; i++)
                {
                    voiceCtrl.TriggerDoublePressOutburst(virtualPlayback: true);
                    string cur = voiceCtrl.LastPlayedCumClipName;
                    if (!string.IsNullOrEmpty(cur))
                    {
                        seenCumNames.Add(cur);
                        if (i > 0 && cur == prevCum) noConsecDup = false;
                        prevCum = cur;
                    }
                    for (int s = 0; s < 120 && voiceCtrl.Phase != PlayableVoiceAndCountdownController.SequencePhase.WaitingForContinue
                                            && voiceCtrl.Phase != PlayableVoiceAndCountdownController.SequencePhase.Idle; s++)
                    {
                        voiceCtrl.StepSimulation(0.25f, virtualPlayback: true);
                    }
                    if (faceCtrl != null) faceCtrl.StopVoice();
                    menuCtrl.SetBpm(70f); // cancels WaitingForContinue -> Idle while preserving _lastCumClipIdx
                }

                bool voiceSeqOk = VerifyVoiceAndCountdownRuntimeInScene(menuCtrl, voiceCtrl.gameObject);
                bool allThreeHit = seenCumNames.Count == 3 && seenCumNames.Contains("cum_1") && seenCumNames.Contains("cum_2") && seenCumNames.Contains("cum_3");
                bool ok = voiceSeqOk && voiceCtrl.CumClipCount == 3 && allThreeHit && noConsecDup;

                string seenJson = "[\"" + string.Join("\",\"", seenCumNames) + "\"]";
                string json = "{"
                    + $"\"ok\":{(ok ? "true" : "false")},"
                    + $"\"cumClipCount\":{voiceCtrl.CumClipCount},"
                    + $"\"allThreeHit\":{(allThreeHit ? "true" : "false")},"
                    + $"\"noConsecDup\":{(noConsecDup ? "true" : "false")},"
                    + $"\"seenCumClips\":{seenJson},"
                    + $"\"voiceSeqOk\":{(voiceSeqOk ? "true" : "false")}"
                    + "}";
                Debug.Log("CUM_SE_UPDATE_DIAG: " + json);
                Debug.Log("RESULT_JSON:" + json);

                if (!ok) EditorApplication.Exit(1);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("CUM_SE_UPDATE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Fast read-only (-diagnoseOnly) verification batch for PlayableVoiceAndCountdownController
        /// (Normal/NSeries voices, sequential cycle-start Idling/N_Idling, Climax/Outburst/Continue, Tab 3 volume).
        /// Does not modify or save any scene or prefab assets.
        /// </summary>
        public static void VerifyVoiceAndCountdownBatch()
        {
            try
            {
                var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                    DefaultPlayableScenePath,
                    UnityEditor.SceneManagement.OpenSceneMode.Single);
                if (!scene.IsValid())
                    throw new InvalidOperationException($"Failed to open '{DefaultPlayableScenePath}'.");

                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var voiceCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableVoiceAndCountdownController>(FindObjectsInactive.Include);
                if (menuCtrl == null || voiceCtrl == null)
                    throw new InvalidOperationException("SettingsMenuController or PlayableVoiceAndCountdownController not found.");

                menuCtrl.InitializeState();
                bool ok = VerifyVoiceAndCountdownRuntimeInScene(menuCtrl, voiceCtrl.gameObject);
                Debug.Log($"RESULT_JSON:{{\"ok\":{(ok ? "true" : "false")}}}");
                EditorApplication.Exit(ok ? 0 : 1);
            }
            catch (Exception ex)
            {
                Debug.LogError("VOICE_VERIFY_ERROR: " + ex);
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }
    }
}
