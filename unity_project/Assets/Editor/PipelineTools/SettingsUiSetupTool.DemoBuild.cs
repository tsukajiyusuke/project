#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRGame.Lipsync;
using VRGame.SoftBody;
using VRGame.UI;
using VRProject.MfpBridge;
using VRProject.Playable;
using VRM;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        private const string DemoStagingFolder = "Assets/__TempDemoBuild";
        private const string DefaultDemoPcExeRelativePath = "work_unity/builds/demo_pc/PzSimDemo.exe";
        private const string DefaultDemoQuestApkRelativePath = "work_unity/builds/PzSimDemo.apk";
        private const string SubtitlesJaAssetPath = "Assets/StreamingAssets/Localization/subtitles/ja.json";

        private static readonly string[] DemoStripExtraNameTokens =
        {
            "Lunabelle",
            "NutsBunny",
            "MhWitch",
            "LiliaMare",
            "Kiriha25",
            "Odango",
            "Kurage",
            "Kusekke",
            "Sarasara"
        };

        private sealed class DemoStagingReport
        {
            public string demoScenePath;
            public string keptSceneId;
            public string keptStateName;
            public string keptAnimClipPath;
            public string keptPartnerControllerName;
            public int keptAnimClipCount;
            public int keptVoiceClipCount;
            public int keptFunscriptCount;
            public int destroyedExtraObjects;
            public int destroyedPartnerControllers;
            public bool strippedCumAndHud;
            public bool strippedSubtitleHud;
        }

        /// <summary>
        /// Fast headless verification of BOTH physical asset stripping (AssetDatabase dependency audit)
        /// AND live runtime DemoEditionPolicy behavior (Tab 3 only, idle-only voices, no Cum, locked
        /// scene/motion/speed/appearance, trimmed VR Controller Guide UI, PC &amp; Quest 3 Tab 3 layout).
        /// Leaves the full-version project 100% untouched upon exit.
        /// </summary>
        [MenuItem("VRGame/Pipeline/Verify Demo Edition (PzSimDemo)")]
        public static void VerifyDemoEditionBatch()
        {
            var errors = new List<string>();
            string prevScenePath = SceneManager.GetActiveScene().path;
            bool pcDepsOk = false;
            bool questDepsOk = false;
            bool runtimeUiOk = false;
            bool runtimeInputsOk = false;
            bool runtimeVoiceCumOk = false;
            bool runtimeGuideOk = false;
            bool runtimeTab3Ok = false;
            bool runtimePartnerAndSpaceOk = false;
            bool demoMenuClosedAndIconOk = false;
            int pcAnimDeps = -1, pcVoiceDeps = -1, pcCumDeps = -1, pcOutfitHairDeps = -1, pcFunscriptDeps = -1, questFunscriptDeps = -1;
            int leftGuideRows = -1, rightGuideRows = -1;

            try
            {
                // 1. Verify Quest 3 Demo physical staging first (must have 0 Funscript packs)
                DemoStagingReport questStage = StageDemoSceneAndAssets(BuildTarget.Android);
                AuditDemoDependencies(questStage.demoScenePath, questStage.keptAnimClipPath, expectFunscriptCount: 0, errors,
                    out _, out _, out _, out _, out questFunscriptDeps);
                questDepsOk = errors.Count == 0 && questFunscriptDeps == 0;

                // 2. Stage PC Demo scene (keeps 1 Funscript pack for initial motion) & audit full dependency graph
                DemoStagingReport pcStage = StageDemoSceneAndAssets(BuildTarget.StandaloneWindows64);
                int errBeforePc = errors.Count;
                AuditDemoDependencies(pcStage.demoScenePath, pcStage.keptAnimClipPath, expectFunscriptCount: 1, errors,
                    out pcAnimDeps, out pcVoiceDeps, out pcCumDeps, out pcOutfitHairDeps, out pcFunscriptDeps);
                pcDepsOk = errors.Count == errBeforePc;

                // 3. Open staged PC Demo scene and verify ALL runtime DemoEditionPolicy rules
                Scene demoScene = EditorSceneManager.OpenScene(pcStage.demoScenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var advCtrl = UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
                var appCtrl = UnityEngine.Object.FindFirstObjectByType<CharacterAppearanceController>(FindObjectsInactive.Include);
                var autoCtrl = UnityEngine.Object.FindFirstObjectByType<AutoTransitionController>(FindObjectsInactive.Include);
                var voiceCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableVoiceAndCountdownController>(FindObjectsInactive.Include);
                var faceCtrl = UnityEngine.Object.FindFirstObjectByType<CharacterFaceExpressionController>(FindObjectsInactive.Include);
                var pcRig = UnityEngine.Object.FindFirstObjectByType<DesktopOrbitCameraRig>(FindObjectsInactive.Include);
                var vrRig = UnityEngine.Object.FindFirstObjectByType<VrLocomotionRigController>(FindObjectsInactive.Include);
                var guideUi = UnityEngine.Object.FindFirstObjectByType<VrControllerGuideUi>(FindObjectsInactive.Include);
                var menuInput = UnityEngine.Object.FindFirstObjectByType<SettingsMenuInputAndPlacement>(FindObjectsInactive.Include);
                var cumCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableCumEffectController>(FindObjectsInactive.Include);
                var subHud = UnityEngine.Object.FindFirstObjectByType<VoiceSubtitleHud>(FindObjectsInactive.Include);
                var seizaCtrl = UnityEngine.Object.FindFirstObjectByType<SeizaSupinePartnerController>(FindObjectsInactive.Include);
                var viewpointCtrl = UnityEngine.Object.FindFirstObjectByType<PartnerEyeViewpointController>(FindObjectsInactive.Include);
                var demoAnim = seizaCtrl != null ? seizaCtrl.GetComponent<Animator>() : null;

                if (menuCtrl == null || advCtrl == null || voiceCtrl == null || faceCtrl == null || guideUi == null)
                {
                    errors.Add("Missing required core controllers in staged Demo scene.");
                }
                else
                {
                    string tmpSave = Path.Combine(Path.GetTempPath(), $"pzsim_demo_verify_{Guid.NewGuid():N}.json");
                    try
                    {
                        DemoEditionPolicy.DemoOverrideForTesting = true;
                        advCtrl.SetQuestQualityLockOverrideForTesting(false);
                        advCtrl.SetCustomSaveFilePathForTesting(tmpSave, () => new DateTime(2027, 1, 2, 4, 30, 0));
                        menuCtrl.InitializeState();
                        Canvas.ForceUpdateCanvases();

                        // 3a. Menu tabs: ONLY Tab 3 (詳細設定) visible & active; SelectTab(0/1/2) forced to 3
                        bool tab0Hidden = !menuCtrl.IsTabButtonVisible(0);
                        bool tab1Hidden = !menuCtrl.IsTabButtonVisible(1);
                        bool tab2Hidden = !menuCtrl.IsTabButtonVisible(2);
                        bool tab3Visible = menuCtrl.IsTabButtonVisible(3);
                        bool startOnTab3 = menuCtrl.ActiveTabIndex == 3;
                        menuCtrl.SelectTab(0);
                        bool stayTab3After0 = menuCtrl.ActiveTabIndex == 3;
                        menuCtrl.SelectTab(1);
                        bool stayTab3After1 = menuCtrl.ActiveTabIndex == 3;
                        menuCtrl.SelectTab(2);
                        bool stayTab3After2 = menuCtrl.ActiveTabIndex == 3;
                        runtimeUiOk = tab0Hidden && tab1Hidden && tab2Hidden && tab3Visible &&
                                      startOnTab3 && stayTab3After0 && stayTab3After1 && stayTab3After2;
                        if (!runtimeUiOk)
                            errors.Add($"Demo tab check failed: vis=[{!tab0Hidden},{!tab1Hidden},{!tab2Hidden},{tab3Visible}] active={menuCtrl.ActiveTabIndex}");

                        // 3b. Locked scene/motion/BPM/AutoTransition/Appearance & PC/VR omitted shortcuts
                        float initBpm = menuCtrl.CurrentBpm;
                        menuCtrl.SetBpm(130f);
                        menuCtrl.SetBpmContinuous(110f);
                        menuCtrl.SetBpmFromSequence(30f);
                        bool bpmLocked = Mathf.Abs(menuCtrl.CurrentBpm - initBpm) < 1e-3f;
                        bool motionBlocked = !menuCtrl.StepActiveMotionSlotWrapped(+1);
                        bool sceneBlocked = !menuCtrl.StepActiveSceneWrapped(+1);
                        bool pcKeyBlocked = pcRig == null || (!pcRig.HandlePcShortcutKey(true, false) && !pcRig.HandlePcShortcutKey(true, true) && !pcRig.HandlePcScrollBpm(1f));
                        bool vrShortcutBlocked = vrRig == null || (!vrRig.ApplyLeftStickSpeedStep(new Vector2(0f, 1f), 0.1f) && !vrRig.HandleMotionCycleButton(+1) && !vrRig.HandleSceneCycleButton(+1));
                        if (autoCtrl != null) autoCtrl.SetAutoTransitionEnabled(true);
                        bool autoOff = autoCtrl == null || !autoCtrl.IsAutoTransitionEnabled;
                        int initOutfit = appCtrl != null ? appCtrl.ActiveOutfitPresetIndex : 0;
                        int initHair = appCtrl != null ? appCtrl.ActiveHairPresetIndex : 0;
                        int initVariant = appCtrl != null ? appCtrl.ActiveBodyVariantIndex : 0;
                        if (appCtrl != null)
                        {
                            appCtrl.SelectOutfitPreset(1);
                            appCtrl.SelectHairPreset(1);
                            appCtrl.SelectBodyVariant(1, allowBlackout: false);
                        }
                        bool appLocked = appCtrl == null || (appCtrl.ActiveOutfitPresetIndex == initOutfit && appCtrl.ActiveHairPresetIndex == initHair && appCtrl.ActiveBodyVariantIndex == initVariant);
                        runtimeInputsOk = bpmLocked && motionBlocked && sceneBlocked && pcKeyBlocked && vrShortcutBlocked && autoOff && appLocked;
                        if (!runtimeInputsOk)
                            errors.Add($"Demo input/lock check failed: bpm={bpmLocked} motion={motionBlocked} scene={sceneBlocked} pcKey={pcKeyBlocked} vr={vrShortcutBlocked} auto={autoOff} app={appLocked}");

                        // 3c. Voice & Cum: Cum stripped/blocked, Normal voice never triggers even over 150s, Idling triggers!
                        bool cumStripped = cumCtrl == null && subHud == null && voiceCtrl.CumClipCount == 0;
                        bool climaxBlocked = !voiceCtrl.TriggerSinglePressClimax(virtualPlayback: true) &&
                                             !voiceCtrl.TriggerDoublePressOutburst(virtualPlayback: true);
                        voiceCtrl.ResetDiagnosticsAndState(12345);
                        for (int step = 0; step < 300; step++)
                            voiceCtrl.StepSimulation(0.5f, virtualPlayback: true); // 150 seconds virtual time
                        bool idleOnlyOk = voiceCtrl.NormalPlayCount == 0 &&
                                          voiceCtrl.ClimaxPlayCount == 0 &&
                                          voiceCtrl.CumPlayCount == 0 &&
                                          voiceCtrl.IdlingPlayCount > 0 &&
                                          voiceCtrl.LastPlayedIdlingClipId.StartsWith("idling_", StringComparison.OrdinalIgnoreCase);
                        runtimeVoiceCumOk = cumStripped && climaxBlocked && idleOnlyOk;
                        if (!runtimeVoiceCumOk)
                            errors.Add($"Demo voice/cum check failed: cumStripped={cumStripped} climaxBlocked={climaxBlocked} normal={voiceCtrl.NormalPlayCount} idling={voiceCtrl.IdlingPlayCount} lastIdle='{voiceCtrl.LastPlayedIdlingClipId}'");

                        // 3d. VR Controller Guide UI (Menu Closed): Left=2 rows (グリップ, スティック押込), Right=3 rows (グリップ, スティック, ホーム長押し)
                        if (menuInput != null) menuInput.SetMenuOpen(false, reposition: false);
                        guideUi.RefreshVisibilityAndText(force: true, vrActiveOverride: true);
                        leftGuideRows = CountGuideActiveRows(guideUi, isLeft: true);
                        rightGuideRows = CountGuideActiveRows(guideUi, isLeft: false);
                        bool leftExact =
                            leftGuideRows == 2 &&
                            guideUi.LeftContainsKey("グリップ") &&
                            guideUi.LeftContainsKey("スティック押込") &&
                            !guideUi.LeftContainsKey("トリガー") &&
                            !guideUi.LeftContainsKey("X / Y") &&
                            !guideUi.LeftContainsKey("スティック上下");
                        bool rightExact =
                            rightGuideRows == 3 &&
                            guideUi.RightContainsKey("グリップ") &&
                            guideUi.RightContainsKey("スティック") &&
                            guideUi.RightContainsKey("ホーム長押し") &&
                            !guideUi.RightContainsKey("トリガー") &&
                            !guideUi.RightContainsKey("A / B") &&
                            !guideUi.RightContainsKey("スティック押込");
                        runtimeGuideOk = leftExact && rightExact;
                        if (!runtimeGuideOk)
                            errors.Add($"Demo VR controller guide check failed: leftRows={leftGuideRows}(ok={leftExact}) rightRows={rightGuideRows}(ok={rightExact})");

                        // 3e. Tab 3 layout: PC Demo hides VoiceInterval & SubtitleSwitch; Quest 3 Demo ALSO hides Quality & Device with 296px collapse
                        bool pcTab3Ok =
                            !advCtrl.IsVoiceIntervalSectionVisible &&
                            !advCtrl.IsSubtitleSwitchVisible &&
                            advCtrl.IsQualitySectionVisible &&
                            advCtrl.IsDeviceSectionVisible;
                        float pcLangY = advCtrl.LanguageSectionRect.anchoredPosition.y;
                        float pcQualY = advCtrl.QualitySectionRect.anchoredPosition.y;
                        advCtrl.SetQuestQualityLockOverrideForTesting(true);
                        Canvas.ForceUpdateCanvases();
                        float qLangY = advCtrl.LanguageSectionRect.anchoredPosition.y;
                        bool q3Tab3Ok =
                            !advCtrl.IsVoiceIntervalSectionVisible &&
                            !advCtrl.IsSubtitleSwitchVisible &&
                            !advCtrl.IsQualitySectionVisible &&
                            !advCtrl.IsDeviceSectionVisible &&
                            Mathf.Abs(qLangY - pcQualY) <= 1f &&
                            Mathf.Abs((qLangY - pcLangY) - Mathf.Abs(pcLangY - pcQualY)) <= 1f;
                        runtimeTab3Ok = pcTab3Ok && q3Tab3Ok;
                        if (!runtimeTab3Ok)
                            errors.Add($"Demo Tab 3 layout check failed: pcTab3Ok={pcTab3Ok} q3Tab3Ok={q3Tab3Ok} langY:{pcLangY:F0}->{qLangY:F0} qualY:{pcQualY:F0}");

                        // 3f. Partner spawn (SeizaSupinePartnerController via copied SelfHandBreastStateBehaviour) & PC Space long-press viewpoint reset!
                        bool stateBehCopied = false;
                        if (demoAnim != null && demoAnim.runtimeAnimatorController is AnimatorController demoAc &&
                            demoAc.layers != null && demoAc.layers.Length > 0 && demoAc.layers[0].stateMachine.defaultState != null)
                        {
                            var behs = demoAc.layers[0].stateMachine.defaultState.behaviours;
                            for (int bi = 0; bi < behs.Length; bi++)
                            {
                                if (behs[bi] is SelfHandBreastStateBehaviour shb && shb.enableSeizaSupinePartner && shb.seizaMotionIndex == 0)
                                {
                                    stateBehCopied = true;
                                    break;
                                }
                            }
                        }

                        bool partnerSpawnedOk = false;
                        bool spaceResetOk = false;
                        if (seizaCtrl != null && demoAnim != null)
                        {
                            bool origForceEdit = seizaCtrl.forceSpawnPartnerInEditMode;
                            try
                            {
                                seizaCtrl.forceSpawnPartnerInEditMode = true;
                                demoAnim.Rebind();
                                demoAnim.Update(0.05f);
                                // Drive SeizaSupinePartnerController in EditMode via explicit RegisterSeizaStateEnter + ApplyImmediate if Unity EditMode skipped SMB callback
                                if (!seizaCtrl.SeizaPartnerActive)
                                {
                                    var stBehs = demoAnim.GetBehaviours<SelfHandBreastStateBehaviour>();
                                    if (stBehs != null && stBehs.Length > 0)
                                        seizaCtrl.RegisterSeizaStateEnter(stBehs[0], stBehs[0].seizaMotionIndex);
                                }
                                var lateMethod = typeof(SeizaSupinePartnerController).GetMethod("LateUpdate",
                                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                                lateMethod?.Invoke(seizaCtrl, null);
                                partnerSpawnedOk = seizaCtrl.SeizaPartnerActive && seizaCtrl.ActivePartnerInstance != null && seizaCtrl.ActivePartnerInstance.activeInHierarchy;

                                if (partnerSpawnedOk && viewpointCtrl != null && pcRig != null)
                                {
                                    bool snapped = viewpointCtrl.SnapImmediatelyNow();
                                    pcRig.SetFirstPersonOffsetsForTesting(28f, -12f, new Vector3(0.25f, 0.1f, -0.15f));
                                    bool beforeOffsetNonZero = Mathf.Abs(pcRig.CurrentFirstPersonYawOffsetDeg) > 10f && pcRig.CurrentFirstPersonPosOffset.sqrMagnitude > 0.01f;
                                    int prevResets = pcRig.SpaceResetCount;
                                    bool fired = pcRig.StepSpaceLongPress(true, pcRig.SpaceLongPressResetSec + 0.05f);
                                    pcRig.StepSpaceLongPress(false, 0.05f);
                                    spaceResetOk = snapped &&
                                                   beforeOffsetNonZero &&
                                                   fired &&
                                                   pcRig.SpaceResetCount == prevResets + 1 &&
                                                   pcRig.ActiveMode == DesktopOrbitCameraRig.DesktopCameraMode.FirstPersonPartnerEye &&
                                                   Mathf.Abs(pcRig.CurrentFirstPersonYawOffsetDeg) < 1e-3f &&
                                                   pcRig.CurrentFirstPersonPosOffset.sqrMagnitude < 1e-6f;
                                }
                            }
                            finally
                            {
                                seizaCtrl.forceSpawnPartnerInEditMode = origForceEdit;
                            }
                        }
                        runtimePartnerAndSpaceOk = stateBehCopied && partnerSpawnedOk && spaceResetOk;
                        if (!runtimePartnerAndSpaceOk)
                            errors.Add($"Demo partner/Space check failed: stateBehCopied={stateBehCopied} partnerSpawned={partnerSpawnedOk} spaceReset={spaceResetOk}");

                        // 3g. Demo starts with Settings Menu UI closed AND preserves PC Standalone app icon
                        bool demoStartClosed = menuInput != null && !menuInput.StartOpen;
                        Texture2D expectedIcon = AssetDatabase.LoadAssetAtPath<Texture2D>(PcAppIconAssetPath);
                        Texture2D[] standaloneIcons = PlayerSettings.GetIcons(NamedBuildTarget.Standalone, IconKind.Any);
                        bool demoPcIconOk = expectedIcon != null && standaloneIcons != null && standaloneIcons.Length > 0 && standaloneIcons.All(t => t == expectedIcon);
                        demoMenuClosedAndIconOk = demoStartClosed && demoPcIconOk;
                        if (!demoMenuClosedAndIconOk)
                            errors.Add($"Demo startup menu/icon check failed: startClosed={demoStartClosed} pcIconOk={demoPcIconOk}(slots={standaloneIcons?.Length ?? 0})");
                    }
                    finally
                    {
                        advCtrl.SetQuestQualityLockOverrideForTesting(null);
                        advCtrl.SetCustomSaveFilePathForTesting(null);
                        DemoEditionPolicy.DemoOverrideForTesting = null;
                        if (File.Exists(tmpSave)) { try { File.Delete(tmpSave); } catch { } }
                    }
                }
            }
            finally
            {
                DemoEditionPolicy.DemoOverrideForTesting = null;
                RestoreSceneAndCleanupDemoStaging(prevScenePath);
            }

            bool pass = errors.Count == 0 && pcDepsOk && questDepsOk && runtimeUiOk &&
                        runtimeInputsOk && runtimeVoiceCumOk && runtimeGuideOk && runtimeTab3Ok && runtimePartnerAndSpaceOk && demoMenuClosedAndIconOk;
            foreach (string e in errors)
                Debug.LogError("DEMO_VERIFY_ERROR: " + e);

            Debug.Log(
                $"DEMO_VERIFY: pass={pass} pcDepsOk={pcDepsOk}(anim={pcAnimDeps},voice={pcVoiceDeps},cum={pcCumDeps},extraOutfitHair={pcOutfitHairDeps},funscript={pcFunscriptDeps}) " +
                $"questDepsOk={questDepsOk}(funscript={questFunscriptDeps}) ui={runtimeUiOk} inputs={runtimeInputsOk} " +
                $"voiceCum={runtimeVoiceCumOk} guide={runtimeGuideOk}(L={leftGuideRows},R={rightGuideRows}) tab3={runtimeTab3Ok} partnerAndSpace={runtimePartnerAndSpaceOk} menuClosedAndIcon={demoMenuClosedAndIconOk} errors={errors.Count}");
            Debug.Log(
                $"RESULT_JSON:{{\"pass\":{pass.ToString().ToLowerInvariant()}," +
                $"\"pc_deps_ok\":{pcDepsOk.ToString().ToLowerInvariant()}," +
                $"\"quest_deps_ok\":{questDepsOk.ToString().ToLowerInvariant()}," +
                $"\"anim_clips\":{pcAnimDeps}," +
                $"\"voice_clips\":{pcVoiceDeps}," +
                $"\"cum_deps\":{pcCumDeps}," +
                $"\"extra_outfit_hair_deps\":{pcOutfitHairDeps}," +
                $"\"pc_funscripts\":{pcFunscriptDeps}," +
                $"\"quest_funscripts\":{questFunscriptDeps}," +
                $"\"runtime_ui_ok\":{runtimeUiOk.ToString().ToLowerInvariant()}," +
                $"\"runtime_inputs_ok\":{runtimeInputsOk.ToString().ToLowerInvariant()}," +
                $"\"runtime_voice_cum_ok\":{runtimeVoiceCumOk.ToString().ToLowerInvariant()}," +
                $"\"runtime_guide_ok\":{runtimeGuideOk.ToString().ToLowerInvariant()}," +
                $"\"guide_left_rows\":{leftGuideRows}," +
                $"\"guide_right_rows\":{rightGuideRows}," +
                $"\"runtime_tab3_ok\":{runtimeTab3Ok.ToString().ToLowerInvariant()}," +
                $"\"runtime_partner_and_space_ok\":{runtimePartnerAndSpaceOk.ToString().ToLowerInvariant()}," +
                $"\"demo_menu_closed_and_icon_ok\":{demoMenuClosedAndIconOk.ToString().ToLowerInvariant()}," +
                $"\"errors\":{errors.Count}}}");

            if (!pass)
                throw new InvalidOperationException($"Demo Edition verification failed with {errors.Count} error(s).");
        }

        /// <summary>
        /// Builds the physically stripped Windows x64 PC Demo (PzSimDemo.exe + sibling README_LOCALIZATION.txt)
        /// with PZSIM_TRIAL defined, productName="PzSimDemo", and packageId="com.bakunyu.PzSim.Demo".
        /// Restores ALL full-version project settings &amp; removes temporary staging in finally.
        /// Args: -outputExe &lt;path&gt; (default: work_unity/builds/demo_pc/PzSimDemo.exe), -devBuild &lt;bool&gt;, -restoreBuildTarget &lt;bool&gt; (default: true)
        /// </summary>
        [MenuItem("VRGame/Pipeline/Build Demo Edition - PC (PzSimDemo.exe)")]
        public static void BuildDemoPcBatch()
        {
            string outArg = GetQuestBuildArg("-outputExe", DefaultDemoPcExeRelativePath);
            bool devBuild = ParseQuestBoolArg("-devBuild", false);
            bool restoreBuildTarget = ParseQuestBoolArg("-restoreBuildTarget", true);
            BuildDemoEditionInternal(BuildTarget.StandaloneWindows64, outArg, devBuild, restoreBuildTarget);
        }

        /// <summary>
        /// Builds the physically stripped Quest 3 Standalone Android Demo (PzSimDemo.apk)
        /// with PZSIM_TRIAL defined, productName="PzSimDemo", packageId="com.bakunyu.PzSim.Demo",
        /// and 0 Funscript packs. Restores ALL full-version project settings &amp; removes temporary staging in finally.
        /// Args: -outputApk &lt;path&gt; (default: work_unity/builds/PzSimDemo.apk), -devBuild &lt;bool&gt;, -restoreBuildTarget &lt;bool&gt; (default: true)
        /// </summary>
        [MenuItem("VRGame/Pipeline/Build Demo Edition - Quest 3 (PzSimDemo.apk)")]
        public static void BuildDemoQuest3ApkBatch()
        {
            string outArg = GetQuestBuildArg("-outputApk", DefaultDemoQuestApkRelativePath);
            bool devBuild = ParseQuestBoolArg("-devBuild", false);
            bool restoreBuildTarget = ParseQuestBoolArg("-restoreBuildTarget", true);
            BuildDemoEditionInternal(BuildTarget.Android, outArg, devBuild, restoreBuildTarget);
        }

        private static void BuildDemoEditionInternal(BuildTarget target, string outRelativeOrAbs, bool devBuild, bool restoreBuildTarget = true)
        {
            BuildTargetGroup targetGroup = target == BuildTarget.Android ? BuildTargetGroup.Android : BuildTargetGroup.Standalone;
            NamedBuildTarget namedTarget = target == BuildTarget.Android ? NamedBuildTarget.Android : NamedBuildTarget.Standalone;

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
            string absOutPath = Path.IsPathRooted(outRelativeOrAbs)
                ? outRelativeOrAbs
                : Path.GetFullPath(Path.Combine(projectRoot, outRelativeOrAbs));
            string outDir = Path.GetDirectoryName(absOutPath);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            // Snapshot full-version project settings & active build target so finally guarantees 100% clean restoration
            BuildTarget origBuildTarget = EditorUserBuildSettings.activeBuildTarget;
            BuildTargetGroup origBuildTargetGroup = BuildPipeline.GetBuildTargetGroup(origBuildTarget);
            string prevScenePath = SceneManager.GetActiveScene().path;
            string origCompany = PlayerSettings.companyName;
            string origProduct = PlayerSettings.productName;
            string origAndroidPkg = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            string origStandalonePkg = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Standalone);
            string origAndroidSymbols = PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android);
            string origStandaloneSymbols = PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Standalone);
            EditorBuildSettingsScene[] origBuildScenes = EditorBuildSettings.scenes;

            string subtitlesAbsPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", SubtitlesJaAssetPath));
            byte[] origSubtitlesBytes = File.Exists(subtitlesAbsPath) ? File.ReadAllBytes(subtitlesAbsPath) : null;

            try
            {
                if (EditorUserBuildSettings.activeBuildTarget != target)
                {
                    Debug.Log($"DEMO_BUILD: Switching active build target to {target}...");
                    if (!EditorUserBuildSettings.SwitchActiveBuildTarget(targetGroup, target))
                        throw new InvalidOperationException($"Failed to switch active build target to {target}.");
                }

                // Stage physically stripped Demo scene & assets
                DemoStagingReport stage = StageDemoSceneAndAssets(target);

                // Temporarily neutralize paid subtitle lines in StreamingAssets/Localization/subtitles/ja.json
                if (origSubtitlesBytes != null)
                {
                    const string demoSubJson = "{\n  \"meta\": {\n    \"languageName\": \"日本語\",\n    \"languageCode\": \"ja\",\n    \"speakerName\": \"\"\n  },\n  \"subtitles\": {}\n}\n";
                    File.WriteAllText(subtitlesAbsPath, demoSubJson, new UTF8Encoding(false));
                }

                // Apply Demo identity (use BuildPlayerOptions.extraScriptingDefines for PZSIM_TRIAL so Editor never reloads mid-batch)
                PlayerSettings.companyName = DemoEditionPolicy.DemoCompanyName;
                PlayerSettings.productName = DemoEditionPolicy.DemoProductName;
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, DemoEditionPolicy.DemoPackageId);
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, DemoEditionPolicy.DemoPackageId);
                if (target == BuildTarget.StandaloneWindows64)
                {
                    PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
                    if (!EnsurePcAppIconConfigured(out string demoIconStatus))
                        throw new InvalidOperationException($"Demo PC app icon setup failed: {demoIconStatus}");
                    Debug.Log($"DEMO_BUILD_ICON: {demoIconStatus}");
                }
                EnsureDefineSymbol(NamedBuildTarget.Android, LilToonDisableOptimizationSymbol, out _);
                EnsureDefineSymbol(NamedBuildTarget.Standalone, LilToonDisableOptimizationSymbol, out _);

                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(stage.demoScenePath, true) };

                var buildOpts = new BuildPlayerOptions
                {
                    scenes = new[] { stage.demoScenePath },
                    locationPathName = absOutPath,
                    target = target,
                    targetGroup = targetGroup,
                    options = devBuild ? BuildOptions.Development : BuildOptions.None,
                    extraScriptingDefines = new[] { DemoEditionPolicy.DefineSymbol, LilToonDisableOptimizationSymbol }
                };

                Debug.Log(
                    $"DEMO_BUILD: Starting {target} Demo build out='{absOutPath}' product='{PlayerSettings.productName}' " +
                    $"pkg='{PlayerSettings.GetApplicationIdentifier(namedTarget)}' animClips={stage.keptAnimClipCount} " +
                    $"voiceClips={stage.keptVoiceClipCount} funscripts={stage.keptFunscriptCount}");

                BuildReport report = BuildPipeline.BuildPlayer(buildOpts);
                BuildSummary summary = report.summary;
                bool outExists = File.Exists(absOutPath);
                double outMb = target == BuildTarget.Android
                    ? (outExists ? new FileInfo(absOutPath).Length / (1024.0 * 1024.0) : 0.0)
                    : (Directory.Exists(outDir)
                        ? Directory.GetFiles(outDir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) / (1024.0 * 1024.0)
                        : 0.0);
                bool siblingReadmeOk = target == BuildTarget.Android ||
                                       File.Exists(Path.Combine(outDir ?? string.Empty, UiLocalizationManager.ReadmeFileName));
                bool subtitlesStrippedOk = true;
                if (target != BuildTarget.Android && !string.IsNullOrEmpty(outDir))
                {
                    string exeStem = Path.GetFileNameWithoutExtension(absOutPath);
                    string builtSubPath = Path.Combine(outDir, exeStem + "_Data", "StreamingAssets", "Localization", "subtitles", "ja.json");
                    if (File.Exists(builtSubPath))
                        subtitlesStrippedOk = File.ReadAllText(builtSubPath, Encoding.UTF8).Contains("\"subtitles\": {}");
                }
                bool pass = summary.result == BuildResult.Succeeded && summary.totalErrors == 0 && outExists && siblingReadmeOk && subtitlesStrippedOk;

                Debug.Log(
                    $"DEMO_BUILD: target={target} result={summary.result} errors={summary.totalErrors} warnings={summary.totalWarnings} " +
                    $"timeSec={summary.totalTime.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture)} " +
                    $"outExists={outExists} totalMb={outMb.ToString("F1", CultureInfo.InvariantCulture)} siblingReadmeOk={siblingReadmeOk} subtitlesStrippedOk={subtitlesStrippedOk}");
                Debug.Log(
                    $"RESULT_JSON:{{\"pass\":{pass.ToString().ToLowerInvariant()}," +
                    $"\"target\":\"{target}\"," +
                    $"\"product_name\":\"{DemoEditionPolicy.DemoProductName}\"," +
                    $"\"package_id\":\"{DemoEditionPolicy.DemoPackageId}\"," +
                    $"\"result\":\"{summary.result}\"," +
                    $"\"errors\":{summary.totalErrors}," +
                    $"\"warnings\":{summary.totalWarnings}," +
                    $"\"out_exists\":{outExists.ToString().ToLowerInvariant()}," +
                    $"\"total_mb\":{outMb.ToString("F1", CultureInfo.InvariantCulture)}," +
                    $"\"sibling_readme_ok\":{siblingReadmeOk.ToString().ToLowerInvariant()}," +
                    $"\"subtitles_stripped_ok\":{subtitlesStrippedOk.ToString().ToLowerInvariant()}," +
                    $"\"out_path\":\"{absOutPath.Replace("\\", "\\\\")}\"}}");

                if (!pass)
                    throw new InvalidOperationException($"Demo build ({target}) failed: result={summary.result} errors={summary.totalErrors} readme={siblingReadmeOk} subStripped={subtitlesStrippedOk}");
            }
            finally
            {
                if (origSubtitlesBytes != null)
                {
                    try { File.WriteAllBytes(subtitlesAbsPath, origSubtitlesBytes); }
                    catch (Exception ex) { Debug.LogError($"DEMO_BUILD: Failed to restore subtitles/ja.json: {ex.Message}"); }
                }

                PlayerSettings.companyName = origCompany;
                PlayerSettings.productName = origProduct;
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, origAndroidPkg);
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, origStandalonePkg);
                PlayerSettings.SetScriptingDefineSymbols(NamedBuildTarget.Android, origAndroidSymbols);
                PlayerSettings.SetScriptingDefineSymbols(NamedBuildTarget.Standalone, origStandaloneSymbols);
                EditorBuildSettings.scenes = origBuildScenes;
                AssetDatabase.SaveAssets();

                RestoreSceneAndCleanupDemoStaging(prevScenePath);

                if (restoreBuildTarget && EditorUserBuildSettings.activeBuildTarget != origBuildTarget)
                {
                    Debug.Log($"DEMO_BUILD: Restoring active build target -> {origBuildTarget}...");
                    EditorUserBuildSettings.SwitchActiveBuildTarget(origBuildTargetGroup, origBuildTarget);
                }
            }
        }

        private static DemoStagingReport StageDemoSceneAndAssets(BuildTarget target)
        {
            CleanupDemoStagingFolder();
            AssetDatabase.CreateFolder("Assets", "__TempDemoBuild");

            string demoScenePath = DemoStagingFolder + "/MilltinaPlayableScene_Demo.unity";
            if (!AssetDatabase.CopyAsset(QuestPlayableScenePath, demoScenePath))
                throw new InvalidOperationException($"Failed to copy '{QuestPlayableScenePath}' to '{demoScenePath}'.");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            Scene demoScene = EditorSceneManager.OpenScene(demoScenePath, OpenSceneMode.Single);
            var report = new DemoStagingReport { demoScenePath = demoScenePath };

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var appCtrl = UnityEngine.Object.FindFirstObjectByType<CharacterAppearanceController>(FindObjectsInactive.Include);
            var voiceCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableVoiceAndCountdownController>(FindObjectsInactive.Include);
            var faceCtrl = UnityEngine.Object.FindFirstObjectByType<CharacterFaceExpressionController>(FindObjectsInactive.Include);
            var mfpBridge = UnityEngine.Object.FindFirstObjectByType<MfpAnimationBridge>(FindObjectsInactive.Include);
            if (menuCtrl == null)
                throw new InvalidOperationException("SettingsMenuController not found in MilltinaPlayableScene.");

            // 1. Resolve exact initial Scene & Motion from full scene's SettingsMenuController
            SettingsUiSceneCatalog srcCatalog = menuCtrl.Catalog;
            if (srcCatalog == null || srcCatalog.scenes == null || srcCatalog.scenes.Length == 0)
                throw new InvalidOperationException("SettingsUiSceneCatalog missing or empty.");

            int initSceneIdx = Mathf.Clamp(menuCtrl.InitialSceneIndex, 0, srcCatalog.scenes.Length - 1);
            SettingsUiSceneCatalog.SceneEntry srcSceneEntry = srcCatalog.scenes[initSceneIdx];
            int initMotionSlot = Mathf.Clamp(menuCtrl.InitialMotionSlotIndex, 0, Mathf.Max(0, srcSceneEntry.motions.Length - 1));
            SettingsUiSceneCatalog.MotionEntry srcMotionEntry = srcSceneEntry.motions[initMotionSlot];

            report.keptSceneId = srcSceneEntry.sceneId;
            report.keptStateName = srcMotionEntry.animatorStateName;

            // 2. Create stripped 1-scene x 1-motion SettingsUiSceneCatalog_Demo.asset
            var demoCatalog = ScriptableObject.CreateInstance<SettingsUiSceneCatalog>();
            demoCatalog.minBpm = srcCatalog.minBpm;
            demoCatalog.maxBpm = srcCatalog.maxBpm;
            demoCatalog.defaultBpm = srcCatalog.defaultBpm;
            demoCatalog.referenceBpmForSpeed1x = srcCatalog.referenceBpmForSpeed1x;
            demoCatalog.snapStepBpm = srcCatalog.snapStepBpm;
            demoCatalog.scrollStepBpm = srcCatalog.scrollStepBpm;
            demoCatalog.scenes = new[]
            {
                new SettingsUiSceneCatalog.SceneEntry
                {
                    sceneId = srcSceneEntry.sceneId,
                    displayName = srcSceneEntry.displayName,
                    postureMode = srcSceneEntry.postureMode,
                    expressionSceneMode = srcSceneEntry.expressionSceneMode,
                    motions = new[] { srcMotionEntry }
                }
            };
            string demoCatalogPath = DemoStagingFolder + "/SettingsUiSceneCatalog_Demo.asset";
            AssetDatabase.CreateAsset(demoCatalog, demoCatalogPath);

            var menuSo = new SerializedObject(menuCtrl);
            menuSo.FindProperty("catalog").objectReferenceValue = demoCatalog;
            menuSo.FindProperty("initialSceneIndex").intValue = 0;
            menuSo.FindProperty("initialMotionSlotIndex").intValue = 0;
            menuSo.FindProperty("initialTabIndex").intValue = DemoEditionPolicy.DemoAllowedTabIndex;
            menuSo.ApplyModifiedPropertiesWithoutUndo();

            var menuInputInDemo = UnityEngine.Object.FindFirstObjectByType<SettingsMenuInputAndPlacement>(FindObjectsInactive.Include);
            if (menuInputInDemo != null && menuInputInDemo.StartOpen)
            {
                menuInputInDemo.EditorSetStartOpen(false);
                EditorUtility.SetDirty(menuInputInDemo);
            }

            // 3. Strip AnimatorController to ONLY the 1 initial motion clip (PZ1_Lap_001)
            Animator milltinaAnim = null;
            GameObject milltinaRoot = null;
            var menuAnimProp = new SerializedObject(menuCtrl).FindProperty("targetAnimator");
            if (menuAnimProp != null)
                milltinaAnim = menuAnimProp.objectReferenceValue as Animator;
            if (milltinaAnim == null && faceCtrl != null)
                milltinaAnim = faceCtrl.GetComponentInParent<Animator>();
            if (milltinaAnim != null)
                milltinaRoot = milltinaAnim.gameObject;

            if (milltinaAnim != null && milltinaAnim.runtimeAnimatorController is AnimatorController srcController)
            {
                string demoCtrlPath = DemoStagingFolder + "/CharacterMotionController_Demo.controller";
                AnimatorController demoCtrl = BuildSingleMotionAnimatorController(
                    srcController, srcMotionEntry.animatorStateName, demoCtrlPath,
                    out int clipCount, out string keptClipAssetPath);
                milltinaAnim.runtimeAnimatorController = demoCtrl;
                EditorUtility.SetDirty(milltinaAnim);
                report.keptAnimClipCount = clipCount;
                report.keptAnimClipPath = keptClipAssetPath;
            }

            // 4. Strip VoiceExpressionLibrary to VoiceCategory.Idling ONLY
            if (faceCtrl != null && faceCtrl.library != null)
            {
                string srcLibPath = AssetDatabase.GetAssetPath(faceCtrl.library);
                string demoLibPath = DemoStagingFolder + "/Milltina_VoiceExpressionLibrary_Demo.asset";
                if (!AssetDatabase.CopyAsset(srcLibPath, demoLibPath))
                    throw new InvalidOperationException($"Failed to clone voice library '{srcLibPath}'.");
                var demoLib = AssetDatabase.LoadAssetAtPath<CharacterVoiceExpressionLibrary>(demoLibPath);
                if (demoLib != null && demoLib.clips != null)
                {
                    demoLib.clips.RemoveAll(c => c == null || c.category != VoiceCategory.Idling);
                    report.keptVoiceClipCount = demoLib.clips.Count;
                    EditorUtility.SetDirty(demoLib);
                }
                faceCtrl.library = demoLib;
                EditorUtility.SetDirty(faceCtrl);
            }

            // 5. Strip Cum Effect, Cum SE clips, ClimaxCountdownHud, and VoiceSubtitleHud
            if (voiceCtrl != null)
            {
                var vSo = new SerializedObject(voiceCtrl);
                SerializedProperty cumArr = vSo.FindProperty("cumClips");
                if (cumArr != null && cumArr.isArray) cumArr.arraySize = 0;
                SerializedProperty cumRef = vSo.FindProperty("cumEffectController");
                if (cumRef != null) cumRef.objectReferenceValue = null;
                SerializedProperty hudRef = vSo.FindProperty("countdownHud");
                if (hudRef != null) hudRef.objectReferenceValue = null;
                vSo.ApplyModifiedPropertiesWithoutUndo();
            }

            foreach (var cumComp in UnityEngine.Object.FindObjectsByType<PlayableCumEffectController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (cumComp != null)
                    UnityEngine.Object.DestroyImmediate(cumComp);
            }
            foreach (var hudComp in UnityEngine.Object.FindObjectsByType<ClimaxCountdownHud>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (hudComp != null)
                    UnityEngine.Object.DestroyImmediate(hudComp);
            }
            foreach (var subHudComp in UnityEngine.Object.FindObjectsByType<VoiceSubtitleHud>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (subHudComp != null)
                {
                    UnityEngine.Object.DestroyImmediate(subHudComp);
                    report.strippedSubtitleHud = true;
                }
            }
            // Destroy any standalone GPZ_Cum* / ClimaxCountdownHud* helper GameObjects
            var allSceneTransforms = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = allSceneTransforms.Length - 1; i >= 0; i--)
            {
                Transform tr = allSceneTransforms[i];
                if (tr == null) continue;
                string n = tr.name;
                if (n.StartsWith("GPZ_Cum", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("GPZ_Viscous", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("GPZ_JetStream", StringComparison.OrdinalIgnoreCase) ||
                    n.StartsWith("ClimaxCountdownHud", StringComparison.OrdinalIgnoreCase))
                {
                    UnityEngine.Object.DestroyImmediate(tr.gameObject);
                }
            }
            report.strippedCumAndHud = true;

            // 6. Strip extra outfits (4), extra hairstyles (5), unused partner controllers (5), and unused variant HeightMaps on Milltina_Playable
            if (milltinaRoot != null)
            {
                if (PrefabUtility.IsPartOfPrefabInstance(milltinaRoot))
                    PrefabUtility.UnpackPrefabInstance(milltinaRoot, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

                report.destroyedExtraObjects = StripMilltinaExtraOutfitsHairsAndParts(milltinaRoot);
                report.destroyedPartnerControllers = StripUnusedPartnerControllersAndHeightMaps(
                    milltinaRoot, srcSceneEntry.postureMode, srcMotionEntry.motionIndex, out string keptPartnerName);
                report.keptPartnerControllerName = keptPartnerName;
            }

            // 7. Strip extra appearance shader variants & extra preset icon sprites on SettingsMenuUI (unpacked only in temp scene)
            if (appCtrl != null)
            {
                GameObject menuRoot = menuCtrl.gameObject;
                if (PrefabUtility.IsPartOfPrefabInstance(menuRoot))
                    PrefabUtility.UnpackPrefabInstance(menuRoot, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

                var appSo = new SerializedObject(appCtrl);
                SerializedProperty svcProp = appSo.FindProperty("appearanceShaderVariants");
                if (svcProp != null) svcProp.objectReferenceValue = null;
                appSo.ApplyModifiedPropertiesWithoutUndo();

                // Strip preview thumbnail sprites & unused GameObjects inside Tab 0 / Tab 1 / Tab 2 pages so paid outfit/hair thumbnails never leak!
                StripUnusedMenuTabPagesInTempScene(menuCtrl);
            }

            // 8. Strip unused EncryptedFunscriptPack references on MfpAnimationBridge
            if (mfpBridge != null)
            {
                var mfpSo = new SerializedObject(mfpBridge);
                SerializedProperty mapArr = mfpSo.FindProperty("stateMappings");
                if (mapArr != null && mapArr.isArray)
                {
                    if (target == BuildTarget.Android)
                    {
                        // Quest 3 standalone omits synced device completely -> 0 Funscript packs bundled!
                        mapArr.arraySize = 0;
                    }
                    else
                    {
                        for (int i = mapArr.arraySize - 1; i >= 0; i--)
                        {
                            SerializedProperty elem = mapArr.GetArrayElementAtIndex(i);
                            string sn = elem.FindPropertyRelative("stateName")?.stringValue ?? string.Empty;
                            bool keep = !string.IsNullOrEmpty(srcMotionEntry.animatorStateName) &&
                                        (string.Equals(sn, srcMotionEntry.animatorStateName, StringComparison.OrdinalIgnoreCase) ||
                                         sn.EndsWith("." + srcMotionEntry.animatorStateName, StringComparison.OrdinalIgnoreCase));
                            if (!keep)
                                mapArr.DeleteArrayElementAtIndex(i);
                        }
                    }
                    report.keptFunscriptCount = mapArr.arraySize;
                }
                mfpSo.ApplyModifiedPropertiesWithoutUndo();
            }

            EditorSceneManager.MarkSceneDirty(demoScene);
            EditorSceneManager.SaveScene(demoScene, demoScenePath);
            AssetDatabase.SaveAssets();
            return report;
        }

        private static AnimatorController BuildSingleMotionAnimatorController(
            AnimatorController srcController,
            string targetStateName,
            string destAssetPath,
            out int keptClipCount,
            out string keptClipAssetPath)
        {
            var dst = AnimatorController.CreateAnimatorControllerAtPath(destAssetPath);
            // Copy all parameters (PostureMode, MotionIndex, MotionSpeed, etc.)
            for (int i = 0; i < srcController.parameters.Length; i++)
            {
                var p = srcController.parameters[i];
                dst.AddParameter(new AnimatorControllerParameter
                {
                    name = p.name,
                    type = p.type,
                    defaultBool = p.defaultBool,
                    defaultFloat = p.defaultFloat,
                    defaultInt = p.defaultInt
                });
            }

            AnimatorState foundState = FindAnimatorStateRecursive(srcController.layers[0].stateMachine, targetStateName);
            if (foundState == null)
                throw new InvalidOperationException($"Could not locate initial AnimatorState '{targetStateName}' in '{srcController.name}'.");

            AnimatorStateMachine dstSm = dst.layers[0].stateMachine;
            AnimatorState singleState = dstSm.AddState(foundState.name);
            singleState.motion = foundState.motion;
            singleState.speed = foundState.speed;
            singleState.speedParameterActive = foundState.speedParameterActive;
            singleState.speedParameter = foundState.speedParameter;
            singleState.mirror = foundState.mirror;
            singleState.mirrorParameterActive = foundState.mirrorParameterActive;
            singleState.mirrorParameter = foundState.mirrorParameter;
            singleState.cycleOffset = foundState.cycleOffset;
            singleState.iKOnFeet = foundState.iKOnFeet;
            singleState.writeDefaultValues = foundState.writeDefaultValues;

            // CRITICAL: Copy ALL StateMachineBehaviours (SelfHandBreastStateBehaviour!) from the source state
            // so SeizaSupinePartnerController spawns the partner, Hand IK / GPZ cleavage activate, and
            // PartnerEyeViewpointController snaps DesktopOrbitCameraRig (enabling Space long-press reset!).
            if (foundState.behaviours != null)
            {
                for (int b = 0; b < foundState.behaviours.Length; b++)
                {
                    StateMachineBehaviour srcBeh = foundState.behaviours[b];
                    if (srcBeh == null) continue;
                    StateMachineBehaviour dstBeh = singleState.AddStateMachineBehaviour(srcBeh.GetType());
                    EditorUtility.CopySerialized(srcBeh, dstBeh);
                }
            }
            if (srcController.layers[0].stateMachine.behaviours != null)
            {
                for (int b = 0; b < srcController.layers[0].stateMachine.behaviours.Length; b++)
                {
                    StateMachineBehaviour srcBeh = srcController.layers[0].stateMachine.behaviours[b];
                    if (srcBeh == null) continue;
                    StateMachineBehaviour dstBeh = dstSm.AddStateMachineBehaviour(srcBeh.GetType());
                    EditorUtility.CopySerialized(srcBeh, dstBeh);
                }
            }

            dstSm.defaultState = singleState;

            keptClipCount = foundState.motion != null ? 1 : 0;
            keptClipAssetPath = foundState.motion != null
                ? AssetDatabase.GetAssetPath(foundState.motion).Replace('\\', '/')
                : string.Empty;
            EditorUtility.SetDirty(dst);
            return dst;
        }

        private static AnimatorState FindAnimatorStateRecursive(AnimatorStateMachine sm, string stateName)
        {
            if (sm == null || string.IsNullOrEmpty(stateName))
                return null;
            foreach (var cs in sm.states)
            {
                if (cs.state != null && string.Equals(cs.state.name, stateName, StringComparison.OrdinalIgnoreCase))
                    return cs.state;
            }
            foreach (var sub in sm.stateMachines)
            {
                AnimatorState nested = FindAnimatorStateRecursive(sub.stateMachine, stateName);
                if (nested != null)
                    return nested;
            }
            return null;
        }

        private static int StripMilltinaExtraOutfitsHairsAndParts(GameObject milltinaRoot)
        {
            int destroyed = 0;

            // Remove extra VRMSpringBone components referencing extra outfits / hairs
            var springs = milltinaRoot.GetComponentsInChildren<VRMSpringBone>(true);
            for (int i = springs.Length - 1; i >= 0; i--)
            {
                VRMSpringBone sp = springs[i];
                if (sp == null) continue;
                string cmt = sp.m_comment ?? string.Empty;
                if (ContainsAnyExtraToken(cmt))
                {
                    UnityEngine.Object.DestroyImmediate(sp);
                    destroyed++;
                }
            }

            // Collect and destroy all extra outfit/hair GameObjects, spring containers, and default-OFF hat/bra meshes
            var allTrs = milltinaRoot.GetComponentsInChildren<Transform>(true);
            var toDestroy = new List<GameObject>();
            for (int i = 0; i < allTrs.Length; i++)
            {
                Transform tr = allTrs[i];
                if (tr == null || tr.gameObject == milltinaRoot) continue;
                string n = tr.name;
                bool isExtra = ContainsAnyExtraToken(n) ||
                               string.Equals(n, "Milltina_cloth_hat", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(n, "Milltina_cloth_bra", StringComparison.OrdinalIgnoreCase);
                if (isExtra)
                    toDestroy.Add(tr.gameObject);
            }

            // Destroy deepest children first to avoid parent-already-destroyed noise
            toDestroy.Sort((a, b) => GetTransformDepth(b.transform).CompareTo(GetTransformDepth(a.transform)));
            for (int i = 0; i < toDestroy.Count; i++)
            {
                if (toDestroy[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(toDestroy[i]);
                    destroyed++;
                }
            }

            // Prune any null RootBones left on remaining default VRMSpringBones
            foreach (var sp in milltinaRoot.GetComponentsInChildren<VRMSpringBone>(true))
            {
                if (sp != null && sp.RootBones != null)
                    sp.RootBones.RemoveAll(b => b == null);
            }

            return destroyed;
        }

        private static Type ResolvePartnerControllerTypeForInitialMotion(int postureMode, int motionIndex)
        {
            switch (postureMode)
            {
                case 0: // Scene 0 (Kneel 0..5) / Scene 1 (Kneel02 6..7)
                    if (motionIndex >= 0 && motionIndex <= 5) return typeof(KneelUprightPartnerController);
                    if (motionIndex >= 6 && motionIndex <= 7) return typeof(Kneel02PartnerController);
                    break;
                case 1: // Scene 2 (Lap 0..6 = SeizaSupine, 7 = ForearmLegGrab)
                    if (motionIndex >= 0 && motionIndex <= 6) return typeof(SeizaSupinePartnerController);
                    if (motionIndex == 7) return typeof(ForearmLegGrabPartnerController);
                    break;
                case 2: // Scene 3 (AllFours)
                    if (motionIndex >= 0 && motionIndex <= 1) return typeof(AllFoursUpperBodyPostureController);
                    break;
                case 3: // Scene 4 (Supine)
                    if (motionIndex >= 0 && motionIndex <= 2) return typeof(SupineStraddlePartnerController);
                    break;
            }
            throw new InvalidOperationException(
                $"Unsupported Demo initial motion (postureMode={postureMode}, motionIndex={motionIndex}) for partner controller stripping.");
        }

        private static int StripUnusedPartnerControllersAndHeightMaps(
            GameObject milltinaRoot,
            int initialPostureMode,
            int initialMotionIndex,
            out string keptPartnerControllerName)
        {
            int removed = 0;
            Type keepType = ResolvePartnerControllerTypeForInitialMotion(initialPostureMode, initialMotionIndex);
            keptPartnerControllerName = keepType.Name;

            Type[] allPartnerTypes =
            {
                typeof(KneelUprightPartnerController),
                typeof(Kneel02PartnerController),
                typeof(SeizaSupinePartnerController),
                typeof(ForearmLegGrabPartnerController),
                typeof(AllFoursUpperBodyPostureController),
                typeof(SupineStraddlePartnerController)
            };

            foreach (Type t in allPartnerTypes)
            {
                if (t == keepType)
                    continue;
                var comps = milltinaRoot.GetComponentsInChildren(t, true);
                for (int i = comps.Length - 1; i >= 0; i--)
                {
                    if (comps[i] != null)
                    {
                        UnityEngine.Object.DestroyImmediate(comps[i]);
                        removed++;
                    }
                }
            }

            // When SeizaSupinePartnerController is kept, retain ONLY the active initial body variant's HeightMapAsset
            if (keepType == typeof(SeizaSupinePartnerController))
            {
                var softBody = milltinaRoot.GetComponentInChildren<SoftBodyBreastController>(true);
                var seizaCtrl = milltinaRoot.GetComponentInChildren<SeizaSupinePartnerController>(true);
                if (seizaCtrl != null && seizaCtrl.variantPartnerCalibrations != null)
                {
                    string keepToken = softBody != null && softBody.bodyShape == MilltinaNoBraBodyShape.NoBra_Big100_Cow0
                        ? "Cow0"
                        : (softBody != null && softBody.bodyShape == MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL ? "PlusXL" : "Cow100");
                    for (int i = 0; i < seizaCtrl.variantPartnerCalibrations.Length; i++)
                    {
                        var cal = seizaCtrl.variantPartnerCalibrations[i];
                        if (cal == null) continue;
                        bool isKept = !string.IsNullOrEmpty(cal.variantName) &&
                                      string.Equals(cal.variantName.Trim(), keepToken, StringComparison.OrdinalIgnoreCase);
                        if (!isKept && !(i == 0 && keepToken == "Cow100" && string.IsNullOrEmpty(cal.variantName)))
                            cal.heightMapAsset = null;
                    }
                    EditorUtility.SetDirty(seizaCtrl);
                }
            }

            return removed;
        }

        private static void StripUnusedMenuTabPagesInTempScene(SettingsMenuController menuCtrl)
        {
            var menuSo = new SerializedObject(menuCtrl);
            SerializedProperty tabsProp = menuSo.FindProperty("tabs");
            if (tabsProp == null || !tabsProp.isArray)
                return;

            for (int i = 0; i < tabsProp.arraySize; i++)
            {
                if (i == DemoEditionPolicy.DemoAllowedTabIndex)
                    continue;
                SerializedProperty tabElem = tabsProp.GetArrayElementAtIndex(i);
                GameObject pageRoot = tabElem.FindPropertyRelative("pageRoot")?.objectReferenceValue as GameObject;
                if (pageRoot != null)
                {
                    // Destroy child controls inside omitted Tab 0/1/2 pages (removes all extra outfit/hair thumbnail sprites!)
                    for (int c = pageRoot.transform.childCount - 1; c >= 0; c--)
                        UnityEngine.Object.DestroyImmediate(pageRoot.transform.GetChild(c).gameObject);
                    pageRoot.SetActive(false);
                }
                UnityEngine.UI.Button btn = tabElem.FindPropertyRelative("button")?.objectReferenceValue as UnityEngine.UI.Button;
                if (btn != null)
                    btn.gameObject.SetActive(false);
            }
        }

        private static void AuditDemoDependencies(
            string demoScenePath,
            string expectedAnimClipPath,
            int expectFunscriptCount,
            List<string> errors,
            out int animCount,
            out int voiceCount,
            out int cumCount,
            out int extraOutfitHairCount,
            out int funscriptCount)
        {
            string[] deps = AssetDatabase.GetDependencies(demoScenePath, recursive: true);
            string normalizedExpectedAnim = (expectedAnimClipPath ?? string.Empty).Replace('\\', '/');
            animCount = 0;
            voiceCount = 0;
            cumCount = 0;
            extraOutfitHairCount = 0;
            funscriptCount = 0;

            var leakedItems = new List<string>();
            for (int i = 0; i < deps.Length; i++)
            {
                string p = deps[i].Replace('\\', '/');
                string ext = Path.GetExtension(p);
                string fileName = Path.GetFileName(p);

                if (string.Equals(ext, ".anim", StringComparison.OrdinalIgnoreCase) &&
                    p.IndexOf("/Assets/Samples/", StringComparison.OrdinalIgnoreCase) < 0 &&
                    !p.StartsWith("Assets/Samples/", StringComparison.OrdinalIgnoreCase))
                {
                    animCount++;
                    bool matchesExpected = !string.IsNullOrEmpty(normalizedExpectedAnim)
                        ? string.Equals(p, normalizedExpectedAnim, StringComparison.OrdinalIgnoreCase)
                        : (fileName.IndexOf("Lap_001", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           fileName.IndexOf("Seiza_001", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!matchesExpected)
                    {
                        leakedItems.Add($"unexpectedAnim:{p}(expected:{normalizedExpectedAnim})");
                    }
                }

                if (fileName.IndexOf("AllFoursHeightMap", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fileName.IndexOf("LapHeightMap_M8", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fileName.IndexOf("LapHeightMap_Seiza_v1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fileName.IndexOf("LapHeightMap_Seiza_v2", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    leakedItems.Add($"unusedHeightMap:{p}");
                }

                if ((p.IndexOf("/Voices/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     p.IndexOf("/Voices_N/", StringComparison.OrdinalIgnoreCase) >= 0) &&
                    (string.Equals(ext, ".wav", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(ext, ".ogg", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(ext, ".mp3", StringComparison.OrdinalIgnoreCase)))
                {
                    voiceCount++;
                    if (fileName.IndexOf("idling", StringComparison.OrdinalIgnoreCase) < 0 ||
                        p.IndexOf("/Voices_N/", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        leakedItems.Add($"nonIdleVoice:{p}");
                    }
                }

                if (p.IndexOf("/Cum/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fileName.IndexOf("GPZ_Cum", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fileName.IndexOf("CumLiquidParticle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fileName.IndexOf("GPZ_Milk", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    cumCount++;
                    leakedItems.Add($"cumAsset:{p}");
                }

                if (ContainsAnyExtraToken(p))
                {
                    extraOutfitHairCount++;
                    leakedItems.Add($"extraOutfitOrHair:{p}");
                }

                if (p.IndexOf("/MfpFunscripts/", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    string.Equals(ext, ".asset", StringComparison.OrdinalIgnoreCase))
                {
                    funscriptCount++;
                }
            }

            if (animCount != 1)
                errors.Add($"Demo dependency audit: expected 1 .anim clip, found {animCount}");
            if (voiceCount == 0)
                errors.Add("Demo dependency audit: expected >= 1 idle voice clip, found 0");
            if (cumCount != 0)
                errors.Add($"Demo dependency audit: expected 0 Cum assets, found {cumCount}");
            if (extraOutfitHairCount != 0)
                errors.Add($"Demo dependency audit: expected 0 extra outfit/hair assets, found {extraOutfitHairCount}");
            if (funscriptCount != expectFunscriptCount)
                errors.Add($"Demo dependency audit: expected {expectFunscriptCount} Funscript pack(s), found {funscriptCount}");
            for (int i = 0; i < Mathf.Min(10, leakedItems.Count); i++)
                errors.Add($"Leaked Demo dependency: {leakedItems[i]}");
        }

        private static int CountGuideActiveRows(VrControllerGuideUi guideUi, bool isLeft)
        {
            int count = 0;
            for (int i = 0; i < 6; i++)
            {
                string key = isLeft ? guideUi.GetLeftRowKey(i) : guideUi.GetRightRowKey(i);
                if (!string.IsNullOrEmpty(key))
                    count++;
            }
            return count;
        }

        private static bool ContainsAnyExtraToken(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;
            for (int i = 0; i < DemoStripExtraNameTokens.Length; i++)
            {
                if (text.IndexOf(DemoStripExtraNameTokens[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static int GetTransformDepth(Transform tr)
        {
            int d = 0;
            while (tr != null)
            {
                d++;
                tr = tr.parent;
            }
            return d;
        }

        private static void RestoreSceneAndCleanupDemoStaging(string prevScenePath)
        {
            string restoreScene = !string.IsNullOrEmpty(prevScenePath) && File.Exists(Path.GetFullPath(Path.Combine(Application.dataPath, "..", prevScenePath)))
                ? prevScenePath
                : QuestPlayableScenePath;
            try
            {
                EditorSceneManager.OpenScene(restoreScene, OpenSceneMode.Single);
            }
            catch { }
            CleanupDemoStagingFolder();
        }

        private static void CleanupDemoStagingFolder()
        {
            if (AssetDatabase.IsValidFolder(DemoStagingFolder))
            {
                AssetDatabase.DeleteAsset(DemoStagingFolder);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }
        }
    }
}
#endif
