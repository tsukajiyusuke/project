#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.XR.Management;
using VRGame.UI;
using VRProject.Playable;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Automatically copies README_LOCALIZATION.txt right next to the built PC executable (e.g. PzSim.exe)
    /// whenever any Standalone PC player build succeeds (Editor UI or batchmode).
    /// </summary>
    public sealed class PcStandaloneBuildPostprocessor : IPostprocessBuildWithReport
    {
        public const string SourceLocalizationReadmeAssetPath = "Assets/StreamingAssets/Localization/README_LOCALIZATION.txt";

        public int callbackOrder => 100;

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report == null)
                return;
            if (report.summary.platformGroup != BuildTargetGroup.Standalone)
                return;
            if (report.summary.result != BuildResult.Succeeded && report.summary.result != BuildResult.Unknown)
                return;

            if (CopyLocalizationReadmeBesideExecutable(report.summary.outputPath, out string destPath, out string error))
            {
                Debug.Log($"PC_BUILD_POSTPROCESS: Copied README_LOCALIZATION.txt -> '{destPath}'");
            }
            else
            {
                Debug.LogError($"PC_BUILD_POSTPROCESS_ERROR: Failed to copy README_LOCALIZATION.txt: {error}");
            }
        }

        public static bool CopyLocalizationReadmeBesideExecutable(string executableOrOutputPath, out string destinationPath, out string error)
        {
            destinationPath = string.Empty;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(executableOrOutputPath))
            {
                error = "outputPath is empty.";
                return false;
            }

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string srcPath = Path.GetFullPath(Path.Combine(projectRoot, SourceLocalizationReadmeAssetPath));
            if (!File.Exists(srcPath))
            {
                error = $"Source file not found: '{srcPath}'";
                return false;
            }

            string targetDir = Directory.Exists(executableOrOutputPath)
                ? executableOrOutputPath
                : Path.GetDirectoryName(Path.GetFullPath(executableOrOutputPath));
            if (string.IsNullOrEmpty(targetDir))
            {
                error = $"Could not resolve directory for '{executableOrOutputPath}'";
                return false;
            }

            Directory.CreateDirectory(targetDir);
            destinationPath = Path.Combine(targetDir, UiLocalizationManager.ReadmeFileName);

            string exeStem = Directory.Exists(executableOrOutputPath)
                ? PlayerSettings.productName
                : Path.GetFileNameWithoutExtension(executableOrOutputPath);
            string androidPkg = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);

            if (!string.IsNullOrWhiteSpace(exeStem) &&
                (!string.Equals(exeStem, "PzSim", StringComparison.Ordinal) ||
                 !string.Equals(androidPkg, "com.bakunyu.PzSim", StringComparison.Ordinal)))
            {
                string txt = File.ReadAllText(srcPath, System.Text.Encoding.UTF8);
                txt = txt.Replace("PzSim_Data/StreamingAssets/Localization/", exeStem + "_Data/StreamingAssets/Localization/");
                if (!string.IsNullOrWhiteSpace(androidPkg))
                    txt = txt.Replace("Android/data/com.bakunyu.PzSim/files/Localization/", $"Android/data/{androidPkg}/files/Localization/");
                File.WriteAllText(destinationPath, txt, new System.Text.UTF8Encoding(false));
            }
            else
            {
                File.Copy(srcPath, destinationPath, overwrite: true);
            }
            return File.Exists(destinationPath);
        }
    }

    public static partial class SettingsUiSetupTool
    {
        private const string DefaultPcExeRelativePath = "work_unity/builds/pc/PzSim.exe";
        private const string XrGeneralSettingsAssetPath = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";
        private const string PcAppIconAssetPath = "Assets/UI/Icons/PzSim_PcIcon.png";
        private const string SettingsMenuUiPrefabPath = "Assets/UI/Prefabs/SettingsMenuUI.prefab";

        private static bool EnsurePcAppIconConfigured(out string iconStatus)
        {
            iconStatus = string.Empty;
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string absIconPath = Path.GetFullPath(Path.Combine(projectRoot, PcAppIconAssetPath));
            if (!File.Exists(absIconPath))
            {
                iconStatus = $"missing:{PcAppIconAssetPath}";
                return false;
            }

            AssetDatabase.ImportAsset(PcAppIconAssetPath, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(PcAppIconAssetPath) as TextureImporter;
            if (importer == null)
            {
                iconStatus = $"no_importer:{PcAppIconAssetPath}";
                return false;
            }

            bool reimport = false;
            if (importer.textureType != TextureImporterType.Default) { importer.textureType = TextureImporterType.Default; reimport = true; }
            if (!importer.sRGBTexture) { importer.sRGBTexture = true; reimport = true; }
            if (!importer.mipmapEnabled) { importer.mipmapEnabled = true; reimport = true; }
            if (importer.npotScale != TextureImporterNPOTScale.None) { importer.npotScale = TextureImporterNPOTScale.None; reimport = true; }
            if (importer.maxTextureSize != 1024) { importer.maxTextureSize = 1024; reimport = true; }
            if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; reimport = true; }
            if (!importer.isReadable) { importer.isReadable = true; reimport = true; }
            if (reimport)
                importer.SaveAndReimport();

            Texture2D iconTex = AssetDatabase.LoadAssetAtPath<Texture2D>(PcAppIconAssetPath);
            if (iconTex == null)
            {
                iconStatus = $"load_null:{PcAppIconAssetPath}";
                return false;
            }

            int[] sizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Any);
            if (sizes == null || sizes.Length == 0)
            {
                iconStatus = "no_standalone_icon_slots";
                return false;
            }

            Texture2D[] existing = PlayerSettings.GetIcons(NamedBuildTarget.Standalone, IconKind.Any);
            bool alreadySet = existing != null && existing.Length == sizes.Length && existing.All(t => t == iconTex);
            if (!alreadySet)
            {
                Texture2D[] icons = new Texture2D[sizes.Length];
                for (int i = 0; i < icons.Length; i++)
                    icons[i] = iconTex;
                PlayerSettings.SetIcons(NamedBuildTarget.Standalone, icons, IconKind.Any);
                AssetDatabase.SaveAssets();
            }

            Texture2D[] verifyIcons = PlayerSettings.GetIcons(NamedBuildTarget.Standalone, IconKind.Any);
            bool ok = verifyIcons != null && verifyIcons.Length == sizes.Length && verifyIcons.All(t => t == iconTex);
            iconStatus = $"slots={sizes.Length} tex={iconTex.name}({iconTex.width}x{iconTex.height}) alreadySet={alreadySet} ok={ok}";
            return ok;
        }

        /// <summary>
        /// Sets SettingsMenuInputAndPlacement.startOpen = false on SettingsMenuUI.prefab &amp; MilltinaPlayableScene.unity
        /// (so the Settings Menu UI starts closed at launch on both PC and Quest 3) AND configures the Windows PC
        /// Standalone application icon (Assets/UI/Icons/PzSim_PcIcon.png) cleanly via Unity APIs.
        /// </summary>
        [MenuItem("VRGame/Pipeline/Configure Startup Menu Closed & PC App Icon")]
        public static void ConfigureStartupMenuClosedAndPcIconBatch()
        {
            bool prefabChanged = false;
            bool prefabStartOpenAfter = true;
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(SettingsMenuUiPrefabPath);
            try
            {
                var input = prefabRoot.GetComponent<SettingsMenuInputAndPlacement>()
                    ?? prefabRoot.GetComponentInChildren<SettingsMenuInputAndPlacement>(true);
                if (input == null)
                    throw new InvalidOperationException($"SettingsMenuInputAndPlacement missing in '{SettingsMenuUiPrefabPath}'.");
                if (input.StartOpen)
                {
                    input.EditorSetStartOpen(false);
                    EditorUtility.SetDirty(input);
                    PrefabUtility.SaveAsPrefabAsset(prefabRoot, SettingsMenuUiPrefabPath);
                    prefabChanged = true;
                }
                prefabStartOpenAfter = input.StartOpen;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }

            bool sceneChanged = false;
            bool sceneStartOpenAfter = true;
            var scene = EditorSceneManager.OpenScene(QuestPlayableScenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
                throw new InvalidOperationException($"Failed to open '{QuestPlayableScenePath}'.");
            var sceneInput = UnityEngine.Object.FindFirstObjectByType<SettingsMenuInputAndPlacement>(FindObjectsInactive.Include);
            if (sceneInput == null)
                throw new InvalidOperationException($"SettingsMenuInputAndPlacement missing in '{QuestPlayableScenePath}'.");
            if (sceneInput.StartOpen)
            {
                var so = new SerializedObject(sceneInput);
                var prop = so.FindProperty("startOpen");
                if (prop != null && prop.prefabOverride)
                {
                    PrefabUtility.RevertPropertyOverride(prop, InteractionMode.AutomatedAction);
                }
                else
                {
                    sceneInput.EditorSetStartOpen(false);
                    EditorUtility.SetDirty(sceneInput);
                }
                EditorSceneManager.SaveScene(scene);
                sceneChanged = true;
            }
            sceneStartOpenAfter = sceneInput.StartOpen;

            bool iconOk = EnsurePcAppIconConfigured(out string iconStatus);
            bool pass = !prefabStartOpenAfter && !sceneStartOpenAfter && iconOk;

            Debug.Log(
                $"STARTUP_MENU_ICON_CFG: pass={pass} prefabStartOpen={prefabStartOpenAfter}(changed={prefabChanged}) " +
                $"sceneStartOpen={sceneStartOpenAfter}(changed={sceneChanged}) pcIcon=({iconStatus})");
            Debug.Log(
                $"RESULT_JSON:{{\"pass\":{pass.ToString().ToLowerInvariant()}," +
                $"\"prefab_start_open\":{prefabStartOpenAfter.ToString().ToLowerInvariant()}," +
                $"\"scene_start_open\":{sceneStartOpenAfter.ToString().ToLowerInvariant()}," +
                $"\"pc_icon_ok\":{iconOk.ToString().ToLowerInvariant()}}}");

            if (!pass)
                throw new InvalidOperationException("Startup menu closed / PC icon configuration failed.");
        }

        /// <summary>
        /// Configures Windows PC Standalone build settings via Unity APIs (never raw YAML edits):
        /// 1. Disables XR InitManagerOnStart for Standalone ONLY so PzSim.exe shows PcStartupModeLauncher's
        ///    PC vs VR selection dialog BEFORE initializing OpenXR (SteamVR / Meta Link / Virtual Desktop).
        /// 2. Explicitly keeps Android (Quest 3) XR InitManagerOnStart = true so Quest 3 boots straight into VR.
        /// 3. Ensures companyName="bakunyu", productName="PzSim", Standalone/Android package ID="com.bakunyu.PzSim",
        ///    and LILTOON_DISABLE_OPTIMIZATION define symbol.
        /// </summary>
        [MenuItem("VRGame/Pipeline/Configure PC Standalone Build Settings")]
        public static void ConfigurePcBuildSettingsBatch()
        {
            PlayerSettings.companyName = QuestCompanyName;
            PlayerSettings.productName = QuestProductName;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, QuestAndroidPackageId);
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, QuestAndroidPackageId);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            EnsureDefineSymbol(NamedBuildTarget.Standalone, LilToonDisableOptimizationSymbol, out string standaloneSymbols);

            var perTarget = LoadXrGeneralSettingsPerBuildTarget();
            if (perTarget == null)
                throw new InvalidOperationException($"Missing '{XrGeneralSettingsAssetPath}'.");

            XRGeneralSettings standaloneXr = perTarget.SettingsForBuildTarget(BuildTargetGroup.Standalone);
            XRGeneralSettings androidXr = perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
            if (standaloneXr == null || androidXr == null)
                throw new InvalidOperationException($"Missing Standalone ({standaloneXr != null}) or Android ({androidXr != null}) XRGeneralSettings.");

            bool standaloneChanged = standaloneXr.InitManagerOnStart;
            if (standaloneXr.InitManagerOnStart)
            {
                standaloneXr.InitManagerOnStart = false;
                EditorUtility.SetDirty(standaloneXr);
            }

            if (!androidXr.InitManagerOnStart)
            {
                androidXr.InitManagerOnStart = true;
                EditorUtility.SetDirty(androidXr);
            }

            EditorUtility.SetDirty(perTarget);
            AssetDatabase.SaveAssets();
            bool pcIconOk = EnsurePcAppIconConfigured(out string pcIconStatus);

            bool pass = !standaloneXr.InitManagerOnStart &&
                        androidXr.InitManagerOnStart &&
                        standaloneXr.Manager != null && standaloneXr.Manager.activeLoaders.Count > 0 &&
                        androidXr.Manager != null && androidXr.Manager.activeLoaders.Count > 0 &&
                        string.Equals(PlayerSettings.productName, QuestProductName, StringComparison.Ordinal) &&
                        string.Equals(PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Standalone), QuestAndroidPackageId, StringComparison.Ordinal) &&
                        pcIconOk;

            Debug.Log(
                $"PC_BUILD_CFG: pass={pass} standaloneInitOnStart={standaloneXr.InitManagerOnStart}(changed={standaloneChanged}) " +
                $"androidInitOnStart={androidXr.InitManagerOnStart} standaloneLoaders={standaloneXr.Manager.activeLoaders.Count} " +
                $"androidLoaders={androidXr.Manager.activeLoaders.Count} productName='{PlayerSettings.productName}' " +
                $"standalonePkg='{PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Standalone)}' symbols='{standaloneSymbols}' pcIcon=({pcIconStatus})");
            Debug.Log(
                $"RESULT_JSON:{{\"pass\":{pass.ToString().ToLowerInvariant()}," +
                $"\"standalone_init_xr_on_start\":{standaloneXr.InitManagerOnStart.ToString().ToLowerInvariant()}," +
                $"\"android_init_xr_on_start\":{androidXr.InitManagerOnStart.ToString().ToLowerInvariant()}," +
                $"\"standalone_loaders\":{standaloneXr.Manager.activeLoaders.Count}," +
                $"\"android_loaders\":{androidXr.Manager.activeLoaders.Count}," +
                $"\"product_name\":\"{PlayerSettings.productName}\"," +
                $"\"default_pc_exe\":\"{DefaultPcExeRelativePath}\"}}");

            if (!pass)
                throw new InvalidOperationException("PC Standalone build configuration validation failed.");
        }

        /// <summary>
        /// Fast headless diagnostic verifying:
        ///   1. XRGeneralSettingsPerBuildTarget: Standalone InitManagerOnStart=false, Android InitManagerOnStart=true, OpenXRLoader active on both.
        ///   2. PcStartupModeLauncher: Win32 TASKDIALOGCONFIG (160B x64) / TASKDIALOG_BUTTON (12B x64) struct layout,
        ///      CLI --vr / --pc / default parsing, localized JA/EN/custom startup.* resolution.
        ///   3. PcStandaloneBuildPostprocessor: copies README_LOCALIZATION.txt right next to PzSim.exe byte-for-byte identical to source.
        ///   4. PlayerSettings: bakunyu / PzSim / com.bakunyu.PzSim.
        /// Safe to run under ANY active build target (including Android) without switching targets or mutating assets.
        /// </summary>
        [MenuItem("VRGame/Pipeline/Verify PC Build & Startup Launcher")]
        public static void VerifyPcBuildAndStartupLauncherBatch()
        {
            var errors = new List<string>();

            // 1. XR InitManagerOnStart split (Standalone=false, Android=true)
            bool xrConfigOk = false;
            var perTarget = LoadXrGeneralSettingsPerBuildTarget();
            if (perTarget == null)
            {
                errors.Add($"Missing '{XrGeneralSettingsAssetPath}'");
            }
            else
            {
                XRGeneralSettings standaloneXr = perTarget.SettingsForBuildTarget(BuildTargetGroup.Standalone);
                XRGeneralSettings androidXr = perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
                bool standaloneOff = standaloneXr != null && !standaloneXr.InitManagerOnStart;
                bool androidOn = androidXr != null && androidXr.InitManagerOnStart;
                bool standaloneHasOpenXr = standaloneXr?.Manager != null &&
                    standaloneXr.Manager.activeLoaders.Any(l => l != null && l.GetType().Name.IndexOf("OpenXR", StringComparison.OrdinalIgnoreCase) >= 0);
                bool androidHasOpenXr = androidXr?.Manager != null &&
                    androidXr.Manager.activeLoaders.Any(l => l != null && l.GetType().Name.IndexOf("OpenXR", StringComparison.OrdinalIgnoreCase) >= 0);
                xrConfigOk = standaloneOff && androidOn && standaloneHasOpenXr && androidHasOpenXr;
                if (!xrConfigOk)
                    errors.Add($"XR config mismatch: standaloneInitOnStart={standaloneXr?.InitManagerOnStart}, androidInitOnStart={androidXr?.InitManagerOnStart}, standaloneOpenXr={standaloneHasOpenXr}, androidOpenXr={androidHasOpenXr}");
            }

            // 2. Win32 TaskDialog struct sizes (exact Pack=1 SDK match: 160 / 12 on x64, 96 / 8 on x86)
            int expectedCfgSize = IntPtr.Size == 8 ? 160 : 96;
            int expectedBtnSize = IntPtr.Size == 8 ? 12 : 8;
            int actualCfgSize = PcStartupModeLauncher.TaskDialogConfigStructSize;
            int actualBtnSize = PcStartupModeLauncher.TaskDialogButtonStructSize;
            bool structLayoutOk = actualCfgSize == expectedCfgSize && actualBtnSize == expectedBtnSize;
            if (!structLayoutOk)
                errors.Add($"Win32 TaskDialog struct size mismatch: cfg={actualCfgSize}(expected {expectedCfgSize}), btn={actualBtnSize}(expected {expectedBtnSize})");

            // 3. CLI flag parsing
            bool cliParseOk =
                PcStartupModeLauncher.ParseCommandLineOverride(new[] { "PzSim.exe" }) == PcStartupLaunchMode.AskUser &&
                PcStartupModeLauncher.ParseCommandLineOverride(new[] { "PzSim.exe", "--vr" }) == PcStartupLaunchMode.Vr &&
                PcStartupModeLauncher.ParseCommandLineOverride(new[] { "PzSim.exe", "-vr" }) == PcStartupLaunchMode.Vr &&
                PcStartupModeLauncher.ParseCommandLineOverride(new[] { "PzSim.exe", "--openxr" }) == PcStartupLaunchMode.Vr &&
                PcStartupModeLauncher.ParseCommandLineOverride(new[] { "PzSim.exe", "--pc" }) == PcStartupLaunchMode.Pc &&
                PcStartupModeLauncher.ParseCommandLineOverride(new[] { "PzSim.exe", "-pc" }) == PcStartupLaunchMode.Pc &&
                PcStartupModeLauncher.ParseCommandLineOverride(new[] { "PzSim.exe", "--desktop" }) == PcStartupLaunchMode.Pc;
            if (!cliParseOk)
                errors.Add("CLI flag parsing verification failed.");

            // 4. Localized dialog strings (default JA, EN fallback, and custom startup.* override)
            bool dialogTextOk = false;
            string tmpDir = Path.Combine(Path.GetTempPath(), $"pzsim_pc_verify_{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(tmpDir);
                PcStartupDialogTexts jaTexts = PcStartupModeLauncher.ResolveDialogTexts("ja", tmpDir);
                PcStartupDialogTexts enTexts = PcStartupModeLauncher.ResolveDialogTexts("en", tmpDir);

                string customJsonPath = Path.Combine(tmpDir, "en.json");
                File.WriteAllText(customJsonPath,
                    "{\"startup\":{\"header\":\"Custom Launch Header\",\"vr_button\":\"Go VR\",\"pc_button\":\"Go PC\"}}",
                    new System.Text.UTF8Encoding(false));
                PcStartupDialogTexts customTexts = PcStartupModeLauncher.ResolveDialogTexts("en", tmpDir);

                dialogTextOk =
                    string.Equals(jaTexts.WindowTitle, "PzSim", StringComparison.Ordinal) &&
                    jaTexts.MainInstruction.Contains("起動モード") &&
                    jaTexts.VrButtonTitle.Contains("VR") &&
                    jaTexts.PcButtonTitle.Contains("PC") &&
                    enTexts.MainInstruction.Contains("Launch Mode") &&
                    string.Equals(customTexts.MainInstruction, "Custom Launch Header", StringComparison.Ordinal) &&
                    string.Equals(customTexts.VrButtonTitle, "Go VR", StringComparison.Ordinal) &&
                    string.Equals(customTexts.PcButtonTitle, "Go PC", StringComparison.Ordinal);
                if (!dialogTextOk)
                    errors.Add($"Dialog text resolution mismatch: ja='{jaTexts.MainInstruction}', en='{enTexts.MainInstruction}', custom='{customTexts.MainInstruction}'");

                // 5. Postprocessor README_LOCALIZATION.txt copy beside PzSim.exe
                string fakeExe = Path.Combine(tmpDir, "build_out", "PzSim.exe");
                bool readmeCopyOk = PcStandaloneBuildPostprocessor.CopyLocalizationReadmeBesideExecutable(fakeExe, out string copiedPath, out string copyErr);
                if (!readmeCopyOk)
                {
                    errors.Add($"README copy failed: {copyErr}");
                }
                else
                {
                    string expectedDest = Path.Combine(tmpDir, "build_out", "README_LOCALIZATION.txt");
                    string srcAbs = Path.GetFullPath(Path.Combine(Application.dataPath, "..", PcStandaloneBuildPostprocessor.SourceLocalizationReadmeAssetPath));
                    byte[] srcBytes = File.ReadAllBytes(srcAbs);
                    byte[] dstBytes = File.ReadAllBytes(copiedPath);
                    string content = File.ReadAllText(copiedPath, System.Text.Encoding.UTF8);
                    bool exactMatch = string.Equals(Path.GetFullPath(copiedPath), Path.GetFullPath(expectedDest), StringComparison.OrdinalIgnoreCase) &&
                                      srcBytes.Length == dstBytes.Length &&
                                      srcBytes.SequenceEqual(dstBytes) &&
                                      content.Contains("PzSim_Data/StreamingAssets/Localization/") &&
                                      content.Contains("Android/data/com.bakunyu.PzSim/files/Localization/");
                    if (!exactMatch)
                    {
                        readmeCopyOk = false;
                        errors.Add($"Copied README verification mismatch at '{copiedPath}'");
                    }
                }

                // 6. PlayerSettings naming & Standalone PC icon sanity
                bool namingOk =
                    string.Equals(PlayerSettings.companyName, QuestCompanyName, StringComparison.Ordinal) &&
                    string.Equals(PlayerSettings.productName, QuestProductName, StringComparison.Ordinal) &&
                    string.Equals(PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Standalone), QuestAndroidPackageId, StringComparison.Ordinal) &&
                    string.Equals(PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android), QuestAndroidPackageId, StringComparison.Ordinal);
                if (!namingOk)
                    errors.Add($"PlayerSettings naming mismatch: company='{PlayerSettings.companyName}', product='{PlayerSettings.productName}'");

                Texture2D expectedIcon = AssetDatabase.LoadAssetAtPath<Texture2D>(PcAppIconAssetPath);
                Texture2D[] standaloneIcons = PlayerSettings.GetIcons(NamedBuildTarget.Standalone, IconKind.Any);
                bool pcIconOk = expectedIcon != null && standaloneIcons != null && standaloneIcons.Length > 0 && standaloneIcons.All(t => t == expectedIcon);
                if (!pcIconOk)
                    errors.Add($"PC Standalone icon mismatch: expected='{PcAppIconAssetPath}', slots={standaloneIcons?.Length ?? 0}");

                // 7. Settings Menu UI starts closed on Prefab & MilltinaPlayableScene
                bool menuStartsClosedOk = false;
                GameObject uiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SettingsMenuUiPrefabPath);
                var uiPrefabInput = uiPrefab != null ? uiPrefab.GetComponentInChildren<SettingsMenuInputAndPlacement>(true) : null;
                var verifyScene = EditorSceneManager.OpenScene(QuestPlayableScenePath, OpenSceneMode.Single);
                var verifySceneInput = verifyScene.IsValid()
                    ? UnityEngine.Object.FindFirstObjectByType<SettingsMenuInputAndPlacement>(FindObjectsInactive.Include)
                    : null;
                menuStartsClosedOk = uiPrefabInput != null && !uiPrefabInput.StartOpen &&
                                     verifySceneInput != null && !verifySceneInput.StartOpen;
                if (!menuStartsClosedOk)
                    errors.Add($"SettingsMenu startOpen expected false: prefab={uiPrefabInput?.StartOpen}, scene={verifySceneInput?.StartOpen}");

                bool pass = errors.Count == 0 && xrConfigOk && structLayoutOk && cliParseOk && dialogTextOk && readmeCopyOk && namingOk && pcIconOk && menuStartsClosedOk;
                foreach (string e in errors)
                    Debug.LogError("PC_VERIFY_ERROR: " + e);

                Debug.Log(
                    $"PC_STARTUP_VERIFY: pass={pass} xrConfigOk={xrConfigOk} structLayoutOk={structLayoutOk}(cfg={actualCfgSize},btn={actualBtnSize}) " +
                    $"cliParseOk={cliParseOk} dialogTextOk={dialogTextOk} readmeCopyOk={readmeCopyOk} namingOk={namingOk} pcIconOk={pcIconOk}(slots={standaloneIcons?.Length ?? 0}) menuStartsClosedOk={menuStartsClosedOk} errors={errors.Count}");
                Debug.Log(
                    $"RESULT_JSON:{{\"pass\":{pass.ToString().ToLowerInvariant()}," +
                    $"\"xr_config_ok\":{xrConfigOk.ToString().ToLowerInvariant()}," +
                    $"\"struct_layout_ok\":{structLayoutOk.ToString().ToLowerInvariant()}," +
                    $"\"taskdialog_cfg_bytes\":{actualCfgSize}," +
                    $"\"taskdialog_btn_bytes\":{actualBtnSize}," +
                    $"\"cli_parse_ok\":{cliParseOk.ToString().ToLowerInvariant()}," +
                    $"\"dialog_text_ok\":{dialogTextOk.ToString().ToLowerInvariant()}," +
                    $"\"readme_copy_ok\":{readmeCopyOk.ToString().ToLowerInvariant()}," +
                    $"\"naming_ok\":{namingOk.ToString().ToLowerInvariant()}," +
                    $"\"pc_icon_ok\":{pcIconOk.ToString().ToLowerInvariant()}," +
                    $"\"menu_starts_closed_ok\":{menuStartsClosedOk.ToString().ToLowerInvariant()}," +
                    $"\"errors\":{errors.Count}}}");

                if (!pass)
                    throw new InvalidOperationException($"PC build & startup launcher verification failed with {errors.Count} error(s).");
            }
            finally
            {
                if (Directory.Exists(tmpDir))
                {
                    try { Directory.Delete(tmpDir, recursive: true); }
                    catch { }
                }
            }
        }

        /// <summary>
        /// Builds a Windows 64-bit PC Standalone player (PzSim.exe) in batchmode and verifies that
        /// README_LOCALIZATION.txt is placed right next to the executable by PcStandaloneBuildPostprocessor.
        /// Args:
        ///   -outputExe <path>     Default: work_unity/builds/pc/PzSim.exe
        ///   -devBuild <bool>      Default: false
        /// </summary>
        [MenuItem("VRGame/Pipeline/Build PC Standalone (Windows x64)")]
        public static void BuildPcStandaloneBatch()
        {
            string outArg = GetQuestBuildArg("-outputExe", DefaultPcExeRelativePath);
            bool devBuild = ParseQuestBoolArg("-devBuild", false);

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
            string absExePath = Path.IsPathRooted(outArg) ? outArg : Path.GetFullPath(Path.Combine(projectRoot, outArg));
            string outDir = Path.GetDirectoryName(absExePath);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
            {
                Debug.Log("PC_BUILD: Switching active build target to StandaloneWindows64...");
                bool switched = EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64);
                if (!switched)
                    throw new InvalidOperationException("Failed to switch active build target to StandaloneWindows64.");
            }

            if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x)
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            if (!EnsurePcAppIconConfigured(out string buildIconStatus))
                throw new InvalidOperationException($"PC Standalone app icon setup failed: {buildIconStatus}");
            Debug.Log($"PC_BUILD_ICON: {buildIconStatus}");

            string[] scenes = EditorBuildSettings.scenes
                .Where(s => s != null && s.enabled && !string.IsNullOrEmpty(s.path))
                .Select(s => s.path)
                .ToArray();
            if (scenes.Length == 0)
                scenes = new[] { QuestPlayableScenePath };

            BuildOptions options = devBuild ? BuildOptions.Development : BuildOptions.None;
            var buildPlayerOptions = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = absExePath,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = options,
                extraScriptingDefines = new[] { LilToonDisableOptimizationSymbol }
            };

            Debug.Log($"PC_BUILD: Starting StandaloneWindows64 build out='{absExePath}' scenes=[{string.Join(",", scenes)}] devBuild={devBuild}");
            BuildReport report = BuildPipeline.BuildPlayer(buildPlayerOptions);
            BuildSummary summary = report.summary;

            bool exeExists = File.Exists(absExePath);
            string siblingReadmePath = Path.Combine(outDir ?? string.Empty, UiLocalizationManager.ReadmeFileName);
            bool siblingReadmeExists = File.Exists(siblingReadmePath);
            double totalMb = Directory.Exists(outDir)
                ? Directory.GetFiles(outDir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) / (1024.0 * 1024.0)
                : 0.0;
            bool pass = summary.result == BuildResult.Succeeded && summary.totalErrors == 0 && exeExists && siblingReadmeExists;

            Debug.Log(
                $"PC_BUILD: result={summary.result} errors={summary.totalErrors} warnings={summary.totalWarnings} " +
                $"timeSec={summary.totalTime.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"exeExists={exeExists} totalMb={totalMb.ToString("F1", CultureInfo.InvariantCulture)} siblingReadmeExists={siblingReadmeExists}");
            Debug.Log(
                $"RESULT_JSON:{{\"pass\":{pass.ToString().ToLowerInvariant()}," +
                $"\"result\":\"{summary.result}\"," +
                $"\"errors\":{summary.totalErrors}," +
                $"\"warnings\":{summary.totalWarnings}," +
                $"\"exe_exists\":{exeExists.ToString().ToLowerInvariant()}," +
                $"\"total_mb\":{totalMb.ToString("F1", CultureInfo.InvariantCulture)}," +
                $"\"sibling_readme_exists\":{siblingReadmeExists.ToString().ToLowerInvariant()}," +
                $"\"time_sec\":{summary.totalTime.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture)}," +
                $"\"exe_path\":\"{absExePath.Replace("\\", "\\\\")}\"}}");

            if (!pass)
                throw new InvalidOperationException($"PC Standalone build failed: result={summary.result} errors={summary.totalErrors} exeExists={exeExists} readmeExists={siblingReadmeExists}");
        }

        private static XRGeneralSettingsPerBuildTarget LoadXrGeneralSettingsPerBuildTarget()
        {
            if (EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget settings) && settings != null)
                return settings;
            return AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(XrGeneralSettingsAssetPath);
        }
    }
}
#endif
