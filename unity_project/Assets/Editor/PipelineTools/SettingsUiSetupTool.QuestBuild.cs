#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        private const string QuestPlayableScenePath = "Assets/Scenes/MilltinaPlayableScene.unity";
        private const string QuestSampleScenePath = "Assets/Scenes/SampleScene.unity";
        private const string LilToonDisableOptimizationSymbol = "LILTOON_DISABLE_OPTIMIZATION";
        private const string QuestCompanyName = "bakunyu";
        private const string QuestProductName = "PzSim";
        private const string QuestAndroidPackageId = "com.bakunyu.PzSim";
        private const string DefaultQuestApkRelativePath = "work_unity/builds/PzSim.apk";

        /// <summary>
        /// Configures Android / Quest 3 build settings via Unity APIs (never raw YAML edits):
        /// 1. Sets PlayerSettings.companyName="bakunyu", productName="PzSim", and Android/Standalone applicationIdentifier="com.bakunyu.PzSim".
        /// 2. Ensures MilltinaPlayableScene.unity is enabled at index 0 in EditorBuildSettings.
        /// 3. Sets Android Minimum API Level to API 32 (Android 12L) for Horizon OS v72..v74+ compatibility.
        /// 4. Adds LILTOON_DISABLE_OPTIMIZATION to Android & Standalone Scripting Define Symbols
        ///    to prevent lilToon 2.4.1 Issue #205 / PR #443 (CBUFFER_START injection into ReferenceUVs pass).
        /// </summary>
        [MenuItem("VRGame/Pipeline/Configure Quest 3 Build Settings")]
        public static void ConfigureQuest3BuildSettingsBatch()
        {
            bool switchTarget = ParseQuestBoolArg("-switchTarget", false);
            if (switchTarget && EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                Debug.Log("QUEST_BUILD_CFG: Switching active build target to Android...");
                if (!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android))
                    throw new InvalidOperationException("Failed to switch active build target to Android.");
            }

            // 0. Set Company / Game name & Package ID (com.bakunyu.PzSim / PzSim)
            PlayerSettings.companyName = QuestCompanyName;
            PlayerSettings.productName = QuestProductName;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, QuestAndroidPackageId);
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, QuestAndroidPackageId);

            // 1. Ensure EditorBuildSettings has MilltinaPlayableScene enabled at index 0
            string playableGuid = AssetDatabase.AssetPathToGUID(QuestPlayableScenePath);
            if (string.IsNullOrEmpty(playableGuid))
                throw new InvalidOperationException($"Playable scene not found: {QuestPlayableScenePath}");

            var newScenes = new List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(QuestPlayableScenePath, true)
            };
            foreach (var existing in EditorBuildSettings.scenes)
            {
                if (existing == null || string.IsNullOrEmpty(existing.path)) continue;
                if (string.Equals(existing.path, QuestPlayableScenePath, StringComparison.OrdinalIgnoreCase)) continue;
                bool keepEnabled = !string.Equals(existing.path, QuestSampleScenePath, StringComparison.OrdinalIgnoreCase) && existing.enabled;
                newScenes.Add(new EditorBuildSettingsScene(existing.path, keepEnabled));
            }
            EditorBuildSettings.scenes = newScenes.ToArray();

            // 2. Android Minimum API Level -> API 32 (Android 12L) so Quest 3 Horizon OS v72 and v74+ both install cleanly
            if (PlayerSettings.Android.minSdkVersion > AndroidSdkVersions.AndroidApiLevel32)
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;

            // Ensure IL2CPP + ARM64 and Adreno 740 Vulkan-safe threading/command-buffer settings for Quest 3 standalone
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetMobileMTRendering(NamedBuildTarget.Android, false);
            UnityEngine.Object[] psAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (psAssets != null && psAssets.Length > 0 && psAssets[0] != null)
            {
                var psSo = new SerializedObject(psAssets[0]);
                var recycleProp = psSo.FindProperty("vulkanEnableCommandBufferRecycling");
                if (recycleProp != null && recycleProp.boolValue)
                {
                    recycleProp.boolValue = false;
                    psSo.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            // 3. Add LILTOON_DISABLE_OPTIMIZATION to Android & Standalone defines (workaround for lilToon 2.4.1 PR #443)
            bool androidAdded = EnsureDefineSymbol(NamedBuildTarget.Android, LilToonDisableOptimizationSymbol, out string androidSymbols);
            bool standaloneAdded = EnsureDefineSymbol(NamedBuildTarget.Standalone, LilToonDisableOptimizationSymbol, out string standaloneSymbols);

            AssetDatabase.SaveAssets();

            string enabledScenes = string.Join(",", EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path));
            string androidPkg = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            string standalonePkg = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Standalone);
            bool pkgOk = string.Equals(androidPkg, QuestAndroidPackageId, StringComparison.Ordinal) &&
                         string.Equals(standalonePkg, QuestAndroidPackageId, StringComparison.Ordinal) &&
                         string.Equals(PlayerSettings.companyName, QuestCompanyName, StringComparison.Ordinal) &&
                         string.Equals(PlayerSettings.productName, QuestProductName, StringComparison.Ordinal);
            Debug.Log(
                $"QUEST_BUILD_CFG: companyName='{PlayerSettings.companyName}' productName='{PlayerSettings.productName}' " +
                $"androidPkg='{androidPkg}' standalonePkg='{standalonePkg}' scenes=[{enabledScenes}] minSdk={(int)PlayerSettings.Android.minSdkVersion} " +
                $"targetSdk={(int)PlayerSettings.Android.targetSdkVersion} arch={PlayerSettings.Android.targetArchitectures} " +
                $"androidDefineAdded={androidAdded} standaloneDefineAdded={standaloneAdded} " +
                $"androidSymbols='{androidSymbols}' standaloneSymbols='{standaloneSymbols}'");
            Debug.Log(
                $"RESULT_JSON:{{\"pass\":{pkgOk.ToString().ToLowerInvariant()}," +
                $"\"company_name\":\"{PlayerSettings.companyName}\"," +
                $"\"product_name\":\"{PlayerSettings.productName}\"," +
                $"\"android_package_id\":\"{androidPkg}\"," +
                $"\"standalone_package_id\":\"{standalonePkg}\"," +
                $"\"default_apk\":\"{DefaultQuestApkRelativePath}\"," +
                $"\"min_sdk\":{(int)PlayerSettings.Android.minSdkVersion}," +
                $"\"android_define_has_liltoon_disable\":{HasSymbol(androidSymbols, LilToonDisableOptimizationSymbol).ToString().ToLowerInvariant()}," +
                $"\"standalone_define_has_liltoon_disable\":{HasSymbol(standaloneSymbols, LilToonDisableOptimizationSymbol).ToString().ToLowerInvariant()}," +
                $"\"playable_scene_enabled\":{(EditorBuildSettings.scenes.Length > 0 && EditorBuildSettings.scenes[0].enabled && string.Equals(EditorBuildSettings.scenes[0].path, QuestPlayableScenePath, StringComparison.OrdinalIgnoreCase)).ToString().ToLowerInvariant()}" +
                "}");
        }

        /// <summary>
        /// Builds a Quest 3 standalone Android APK in batchmode and validates 0 build/shader errors.
        /// Args:
        ///   -outputApk <path>           Default: work_unity/builds/PzSim.apk
        ///   -devBuild <true|false>      Default: false
        ///   -reimportContainers <bool>  Default: false (reimports GPZ_lilSSRT & lilSSRT .lilcontainer assets first)
        /// </summary>
        [MenuItem("VRGame/Pipeline/Build Quest 3 APK")]
        public static void BuildQuest3ApkBatch()
        {
            string outArg = GetQuestBuildArg("-outputApk", DefaultQuestApkRelativePath);
            bool devBuild = ParseQuestBoolArg("-devBuild", false);
            bool reimportContainers = ParseQuestBoolArg("-reimportContainers", false);

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
            string absApkPath = Path.IsPathRooted(outArg) ? outArg : Path.GetFullPath(Path.Combine(projectRoot, outArg));
            string outDir = Path.GetDirectoryName(absApkPath);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            bool compileDefineActive =
#if LILTOON_DISABLE_OPTIMIZATION
                true;
#else
                false;
#endif

            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                Debug.Log("QUEST_APK_BUILD: Switching active build target to Android...");
                bool switched = EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
                if (!switched)
                    throw new InvalidOperationException("Failed to switch active build target to Android.");
            }

            if (reimportContainers)
            {
                string[] containerFolders =
                {
                    "Assets/Shaders/GPZ_lilSSRT/Shaders",
                    "Assets/MeltzzZ/lilSSRT/Shaders"
                };
                int reimported = 0;
                foreach (string folder in containerFolders)
                {
                    if (!AssetDatabase.IsValidFolder(folder)) continue;
                    string absFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", folder));
                    foreach (string file in Directory.GetFiles(absFolder, "*.lilcontainer", SearchOption.AllDirectories))
                    {
                        string rel = "Assets" + file.Substring(Application.dataPath.Length).Replace('\\', '/');
                        AssetDatabase.ImportAsset(rel, ImportAssetOptions.ForceUpdate);
                        reimported++;
                    }
                }
                Debug.Log($"QUEST_APK_BUILD: Reimported {reimported} .lilcontainer shader assets.");
            }

            string[] scenes = EditorBuildSettings.scenes
                .Where(s => s != null && s.enabled && !string.IsNullOrEmpty(s.path))
                .Select(s => s.path)
                .ToArray();
            if (scenes.Length == 0)
                scenes = new[] { QuestPlayableScenePath };

            BuildOptions options = BuildOptions.None;
            if (devBuild)
                options |= BuildOptions.Development;

            var buildPlayerOptions = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = absApkPath,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = options
            };

            Debug.Log(
                $"QUEST_APK_BUILD: Starting Android build out='{absApkPath}' scenes=[{string.Join(",", scenes)}] " +
                $"devBuild={devBuild} compileDefineActive={compileDefineActive} minSdk={(int)PlayerSettings.Android.minSdkVersion}");

            BuildReport report = BuildPipeline.BuildPlayer(buildPlayerOptions);
            BuildSummary summary = report.summary;
            bool apkExists = File.Exists(absApkPath);
            long apkBytes = apkExists ? new FileInfo(absApkPath).Length : 0L;
            double apkMb = apkBytes / (1024.0 * 1024.0);
            bool pass = summary.result == BuildResult.Succeeded && summary.totalErrors == 0 && apkExists && apkBytes > 1024 * 1024;

            Debug.Log(
                $"QUEST_APK_BUILD: result={summary.result} errors={summary.totalErrors} warnings={summary.totalWarnings} " +
                $"timeSec={summary.totalTime.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"apkExists={apkExists} apkMb={apkMb.ToString("F1", CultureInfo.InvariantCulture)} compileDefineActive={compileDefineActive}");

            Debug.Log(
                "RESULT_JSON:{" +
                $"\"pass\":{pass.ToString().ToLowerInvariant()}," +
                $"\"result\":\"{summary.result}\"," +
                $"\"errors\":{summary.totalErrors}," +
                $"\"warnings\":{summary.totalWarnings}," +
                $"\"compile_define_active\":{compileDefineActive.ToString().ToLowerInvariant()}," +
                $"\"apk_exists\":{apkExists.ToString().ToLowerInvariant()}," +
                $"\"apk_mb\":{apkMb.ToString("F1", CultureInfo.InvariantCulture)}," +
                $"\"time_sec\":{summary.totalTime.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture)}," +
                $"\"apk_path\":\"{absApkPath.Replace("\\", "\\\\")}\"" +
                "}");

            if (!pass)
                throw new InvalidOperationException($"Quest 3 Android APK build failed: result={summary.result} errors={summary.totalErrors}");
        }

        private static bool EnsureDefineSymbol(NamedBuildTarget target, string symbol, out string resultingSymbols)
        {
            string current = PlayerSettings.GetScriptingDefineSymbols(target) ?? string.Empty;
            var list = current
                .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();
            bool added = false;
            if (!list.Any(s => string.Equals(s, symbol, StringComparison.Ordinal)))
            {
                list.Add(symbol);
                added = true;
            }
            resultingSymbols = string.Join(";", list);
            if (added)
                PlayerSettings.SetScriptingDefineSymbols(target, resultingSymbols);
            return added;
        }

        private static bool HasSymbol(string symbols, string targetSymbol)
        {
            if (string.IsNullOrEmpty(symbols)) return false;
            return symbols
                .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Any(s => string.Equals(s.Trim(), targetSymbol, StringComparison.Ordinal));
        }

        private static string GetQuestBuildArg(string flag, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return fallback;
        }

        private static bool ParseQuestBoolArg(string flag, bool fallback)
        {
            string raw = GetQuestBuildArg(flag, string.Empty);
            if (string.IsNullOrEmpty(raw)) return fallback;
            return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) || raw == "1";
        }
    }
}
#endif
