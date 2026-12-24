using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using VRM;
using VRGame.SoftBody;
using VRGame.UI;
using VRProject.Playable;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        private const string PaizuriAudioFolder = "Assets/Audio/SE/GPZ_A_Paizuri";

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

            Debug.Log(
                $"PAIZURI_SE_WIRE: Wired PaizuriMotionAudioController on '{characterGo.name}' " +
                $"(in={inClips.Length}, out={outClips.Length}, smash={smashClips.Length}, slide={slideClips.Length}, listener={(mainCam != null)})");
        }

        private static AudioClip[] LoadAndConfigureClips(string[] fileNames, bool isLoop)
        {
            var clips = new AudioClip[fileNames.Length];
            for (int i = 0; i < fileNames.Length; i++)
            {
                string assetPath = $"{PaizuriAudioFolder}/{fileNames[i]}";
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
    }
}
