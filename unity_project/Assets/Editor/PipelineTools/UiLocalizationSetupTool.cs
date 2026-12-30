#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRGame.UI;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Reusable editor pipeline tool for external JSON UI localization:
    ///   - Binds UiLocalizedText keys onto all static TMP_Text labels inside SettingsMenuUI.prefab
    ///   - Exports/syncs Assets/StreamingAssets/Localization/ui_text.json cleanly as nested UTF-8 JSON
    ///   - Verifies end-to-end startup & live-reload localization across ALL Menu tabs (0..3) and VR Controller Guide UI
    /// </summary>
    public static class UiLocalizationSetupTool
    {
        private const string SettingsMenuPrefabPath = "Assets/UI/Prefabs/SettingsMenuUI.prefab";
        private const string PlayableScenePath = "Assets/Scenes/MilltinaPlayableScene.unity";
        private const string DefaultJsonAssetPath = "Assets/StreamingAssets/Localization/ui_text.json";

        [MenuItem("Tools/VR Pipeline/Bind UI Localization Keys & Export Default JSON")]
        public static void BindAndGenerateInteractive()
        {
            BindAndGenerateDefaultJson();
        }

        public static void BindAndGenerateDefaultJsonBatch()
        {
            bool ok = BindAndGenerateDefaultJson();
            if (!ok) EditorApplication.Exit(1);
        }

        public static void VerifyExternalUiLocalizationBatch()
        {
            bool ok = VerifyExternalUiLocalization();
            if (!ok) EditorApplication.Exit(1);
        }

        public static bool BindAndGenerateDefaultJson()
        {
            WriteDefaultJsonToStreamingAssets();

            int boundCount = 0;
            List<string> unmapped = new List<string>();
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(SettingsMenuPrefabPath);
            if (prefabRoot == null)
            {
                Debug.LogError($"UI_L10N_BIND_ERR: Failed to load prefab '{SettingsMenuPrefabPath}'.");
                return false;
            }
            try
            {
                BindStaticKeysOnSettingsMenuRoot(prefabRoot, out boundCount, out unmapped);
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, SettingsMenuPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            bool ok = boundCount >= 35 && unmapped.Count == 0 && File.Exists(Path.GetFullPath(Path.Combine(Application.dataPath, "..", DefaultJsonAssetPath)));
            foreach (string u in unmapped)
                Debug.LogError("UI_L10N_UNMAPPED_STATIC_TMP: " + u);

            Debug.Log($"UI_L10N_BIND_DIAG: ok={ok} boundStaticKeys={boundCount} unmappedStatic={unmapped.Count} defaultKeys={UiLocalizationManager.DefaultKeyCount} json='{DefaultJsonAssetPath}'");
            Debug.Log($"RESULT_JSON: {{\"ok\":{(ok ? "true" : "false")},\"boundStaticKeys\":{boundCount},\"unmappedStatic\":{unmapped.Count},\"defaultKeys\":{UiLocalizationManager.DefaultKeyCount}}}");
            return ok;
        }

        /// <summary>
        /// Binds UiLocalizedText components onto every static label inside SettingsMenuUI.
        /// Safe to call both standalone and during SettingsUiSetupTool prefab generation.
        /// </summary>
        public static void BindStaticKeysOnSettingsMenuRoot(GameObject menuRoot, out int boundCount, out List<string> unmappedStaticPaths)
        {
            boundCount = 0;
            unmappedStaticPaths = new List<string>();
            if (menuRoot == null) return;

            TMP_Text[] allTmps = menuRoot.GetComponentsInChildren<TMP_Text>(includeInactive: true);
            for (int i = 0; i < allTmps.Length; i++)
            {
                TMP_Text tmp = allTmps[i];
                if (tmp == null) continue;
                string relPath = GetRelativePath(menuRoot.transform, tmp.transform);
                string key = ResolveStaticKeyForPath(relPath, tmp.text);
                if (!string.IsNullOrEmpty(key))
                {
                    var loc = tmp.GetComponent<UiLocalizedText>();
                    if (loc == null) loc = tmp.gameObject.AddComponent<UiLocalizedText>();
                    loc.SetKey(key, autoFit: true);
                    EditorUtility.SetDirty(loc);
                    boundCount++;
                    continue;
                }

                // Audit: flag any unmapped TMP_Text that still carries Japanese text and is NOT driven dynamically by a runtime controller
                if (ContainsJapanese(tmp.text) && !IsKnownDynamicTmpPath(relPath))
                {
                    unmappedStaticPaths.Add($"{relPath} => \"{tmp.text}\"");
                }
            }
        }

        private static string ResolveStaticKeyForPath(string relPath, string currentText)
        {
            string p = relPath.Replace('\\', '/');

            // Top tabs
            if (p.EndsWith("/Tab_0/Label", StringComparison.Ordinal)) return "menu.tabs.scene_motion";
            if (p.EndsWith("/Tab_1/Label", StringComparison.Ordinal)) return "menu.tabs.auto_transition";
            if (p.EndsWith("/Tab_2/Label", StringComparison.Ordinal)) return "menu.tabs.character";
            if (p.EndsWith("/Tab_3/Label", StringComparison.Ordinal)) return "menu.tabs.advanced";

            // Quit card + Quit modal
            if (p.Contains("/QuitCard/QuitGameButton/") && p.EndsWith("/Label", StringComparison.Ordinal)) return "menu.quit.button";
            if (p.Contains("/QuitConfirmModal/") && p.EndsWith("/ModalTitle", StringComparison.Ordinal)) return "menu.quit.modal_title";
            if (p.Contains("/QuitConfirmModal/") && p.EndsWith("/PromptText", StringComparison.Ordinal)) return "menu.quit.modal_prompt";
            if (p.Contains("/QuitConfirmModal/") && p.EndsWith("/CancelQuitButton/Label", StringComparison.Ordinal)) return "menu.quit.cancel";
            if (p.Contains("/QuitConfirmModal/") && p.EndsWith("/ConfirmQuitButton/Label", StringComparison.Ordinal)) return "menu.quit.confirm";

            // Tab 0: Scene & Motion
            if (p.Contains("/Page_SceneMotion/"))
            {
                if (p.EndsWith("/SceneHeaderRow/Title", StringComparison.Ordinal)) return "scene_motion.scene_header";
                if (p.EndsWith("/MotionColumn/Title", StringComparison.Ordinal)) return "scene_motion.motion_header";
                if (p.EndsWith("/SpeedGaugeColumn/Title", StringComparison.Ordinal)) return "scene_motion.speed_header";
                if (p.EndsWith("/ResetButton/Label", StringComparison.Ordinal)) return "scene_motion.reset";
            }

            // Tab 1: Auto Transition
            if (p.Contains("/Page_AutoTransition/"))
            {
                if (p.EndsWith("/PlaylistTitle", StringComparison.Ordinal)) return "auto_transition.playlist_title";
                if (p.EndsWith("/LoopPill/Label", StringComparison.Ordinal)) return "auto_transition.loop";
                if (p.EndsWith("/ShufflePill/Label", StringComparison.Ordinal)) return "auto_transition.shuffle";
                if (p.EndsWith("/AddMotionButton/Label", StringComparison.Ordinal)) return "auto_transition.add_motion";
                if (p.EndsWith("/BpmRangeSlider/Title", StringComparison.Ordinal)) return "auto_transition.speed_range";
                if (p.EndsWith("/ReachTimeSlider/Title", StringComparison.Ordinal)) return "auto_transition.reach_time";
                if (p.EndsWith("/TransitionTimeSlider/Title", StringComparison.Ordinal)) return "auto_transition.transition_time";
                if (p.EndsWith("/CurveSectionTitle", StringComparison.Ordinal)) return "auto_transition.speed_curve_title";
                if (p.EndsWith("/DecelerateLabel", StringComparison.Ordinal)) return "auto_transition.decelerate_after_peak";
                if (p.Contains("/MotionPickerPopup/") && p.EndsWith("/CloseButton/Label", StringComparison.Ordinal)) return "auto_transition.picker_close";
            }

            // Tab 2: Character Appearance
            if (p.Contains("/Page_Character/"))
            {
                if (p.EndsWith("/OutfitSection/Title", StringComparison.Ordinal)) return "character.outfit_header";
                if (p.EndsWith("/OutfitSection/PartsArea/PartsLabel", StringComparison.Ordinal)) return "character.outfit_parts_label";
                if (p.EndsWith("/HairstyleSection/Title", StringComparison.Ordinal)) return "character.hair_header";
                if (p.EndsWith("/HairstyleSection/PartsArea/PartsLabel", StringComparison.Ordinal)) return "character.hair_parts_label";
                if (p.EndsWith("/BodyTitle", StringComparison.Ordinal)) return "character.body_header";
                if (p.EndsWith("/HairResetButton/Label", StringComparison.Ordinal) || p.EndsWith("/ResetButton/Label", StringComparison.Ordinal)) return "character.reset";
            }

            // Tab 3: Advanced Settings
            if (p.Contains("/Page_AdvancedSettings/") || p.Contains("/Page_Advanced/") || p.Contains("/Page_Settings/"))
            {
                if (p.EndsWith("/SaveSection/HeaderTitle", StringComparison.Ordinal)) return "advanced.save.header";
                if (p.EndsWith("/SaveSection/SaveButton/Label", StringComparison.Ordinal)) return "advanced.save.save_button";
                if (p.EndsWith("/SaveSection/LoadButton/Label", StringComparison.Ordinal)) return "advanced.save.load_button";
                if (p.EndsWith("/GazeSection/HeaderTitle", StringComparison.Ordinal)) return "advanced.eye_gaze.header";
                if (p.Contains("/VoiceIntervalSection/") && p.EndsWith("/Title", StringComparison.Ordinal)) return "advanced.voice_interval.header";
                if (p.EndsWith("/BrightnessSection/HeaderTitle", StringComparison.Ordinal)) return "advanced.brightness.header";
                if (p.EndsWith("/VolumeSection/HeaderTitle", StringComparison.Ordinal)) return "advanced.volume.header";
                if (p.EndsWith("/MainVolumeRow/Label", StringComparison.Ordinal)) return "advanced.volume.main";
                if (p.EndsWith("/VoiceVolumeRow/Label", StringComparison.Ordinal)) return "advanced.volume.voice";
                if (p.EndsWith("/SeVolumeRow/Label", StringComparison.Ordinal)) return "advanced.volume.se";
                if (p.EndsWith("/QualitySection/HeaderTitle", StringComparison.Ordinal)) return "advanced.quality.header";
                if (p.EndsWith("/DeviceSection/HeaderTitle", StringComparison.Ordinal)) return "advanced.device.header";
                if (p.EndsWith("/DeviceSection/StatusPrefix", StringComparison.Ordinal)) return "advanced.device.status_prefix";
                if (p.EndsWith("/DeviceSection/DelayLabel", StringComparison.Ordinal)) return "advanced.device.delay_label";
                if (p.EndsWith("/ResetSettingsButton/Label", StringComparison.Ordinal)) return "advanced.reset_button";
                if (p.Contains("/OverwriteConfirmModal/") && p.EndsWith("/ModalTitle", StringComparison.Ordinal)) return "advanced.save.overwrite_title";
                if (p.Contains("/OverwriteConfirmModal/") && p.EndsWith("/CancelButton/Label", StringComparison.Ordinal)) return "advanced.save.overwrite_cancel";
                if (p.Contains("/OverwriteConfirmModal/") && p.EndsWith("/ConfirmOverwriteButton/Label", StringComparison.Ordinal)) return "advanced.save.overwrite_confirm";
            }

            return string.Empty;
        }

        private static bool IsKnownDynamicTmpPath(string relPath)
        {
            string p = relPath.Replace('\\', '/');
            return p.Contains("/SceneBtn_")
                || p.Contains("/MotionBtn_")
                || p.EndsWith("/HintText", StringComparison.Ordinal)
                || p.EndsWith("/BadgeLabel", StringComparison.Ordinal)
                || p.EndsWith("/PlaylistCount", StringComparison.Ordinal)
                || p.Contains("/SceneBadge/")
                || p.EndsWith("/AutoTransitionLabel", StringComparison.Ordinal)
                || p.Contains("/PlaylistChip_")
                || p.EndsWith("/SelectedHeader", StringComparison.Ordinal)
                || p.EndsWith("/ValueText", StringComparison.Ordinal)
                || p.EndsWith("/CurveTitle", StringComparison.Ordinal)
                || p.EndsWith("/CurveNameHeader", StringComparison.Ordinal)
                || p.EndsWith("/PickerTitle", StringComparison.Ordinal)
                || p.Contains("/PickerMotionBtn_")
                || p.Contains("/PickMotionBtn_")
                || p.Contains("/PresetSlot_")
                || p.Contains("/Chip_")
                || p.Contains("/BodyVariantBtn_")
                || p.Contains("/HairColorTab/")
                || p.Contains("/EyeColorTab/")
                || p.Contains("/HairColorModeBtn/")
                || p.Contains("/EyeColorModeBtn/")
                || p.Contains("/SaveSlot_")
                || p.EndsWith("/StateLabel", StringComparison.Ordinal)
                || p.Contains("/BrightnessBtn_")
                || p.Contains("/QualityBtn_")
                || p.Contains("/QualityButtonsRow/")
                || p.Contains("/DeviceRunButton/")
                || p.EndsWith("/StatusValue", StringComparison.Ordinal)
                || p.EndsWith("/DelayReadout", StringComparison.Ordinal)
                || (p.Contains("/OverwriteConfirmModal/") && (p.EndsWith("/PromptText", StringComparison.Ordinal) || p.EndsWith("/TimestampText", StringComparison.Ordinal)));
        }

        private static bool ContainsJapanese(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= '\u3040' && c <= '\u30FF') || (c >= '\u4E00' && c <= '\u9FFF'))
                    return true;
            }
            return false;
        }

        private static string GetRelativePath(Transform root, Transform target)
        {
            var stack = new Stack<string>();
            Transform cur = target;
            while (cur != null && cur != root)
            {
                stack.Push(cur.name);
                cur = cur.parent;
            }
            return "/" + string.Join("/", stack);
        }

        /// <summary>
        /// Writes a cleanly grouped, human-editable nested UTF-8 JSON file to Assets/StreamingAssets/Localization/ui_text.json.
        /// </summary>
        public static void WriteDefaultJsonToStreamingAssets()
        {
            string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", DefaultJsonAssetPath));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));

            var defaults = UiLocalizationManager.GetBuiltinDefaults();
            string json = BuildPrettyNestedJson(
                languageName: "日本語 (Default)",
                languageCode: "ja",
                fontFile: string.Empty,
                notes: "UTF-8で編集・保存してください。{0} や {1} などのプレースホルダーは消さずに残してください。詳しくは README_LOCALIZATION.txt をご覧ください。",
                entries: defaults);

            File.WriteAllText(fullPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            Debug.Log($"UI_L10N_JSON_WRITTEN: path='{DefaultJsonAssetPath}' keys={defaults.Count}");
        }

        private sealed class JsonNode
        {
            public string Value;
            public readonly List<(string key, JsonNode node)> Children = new List<(string, JsonNode)>();

            public JsonNode GetOrAddChild(string key)
            {
                for (int i = 0; i < Children.Count; i++)
                {
                    if (string.Equals(Children[i].key, key, StringComparison.Ordinal))
                        return Children[i].node;
                }
                var child = new JsonNode();
                Children.Add((key, child));
                return child;
            }
        }

        private static string BuildPrettyNestedJson(
            string languageName,
            string languageCode,
            string fontFile,
            string notes,
            IReadOnlyDictionary<string, string> entries)
        {
            var root = new JsonNode();
            var meta = root.GetOrAddChild("meta");
            meta.GetOrAddChild("languageName").Value = languageName;
            meta.GetOrAddChild("languageCode").Value = languageCode;
            meta.GetOrAddChild("fontFile").Value = fontFile;
            meta.GetOrAddChild("notes").Value = notes;

            foreach (var kv in entries)
            {
                string[] parts = kv.Key.Split('.');
                JsonNode cur = root;
                for (int i = 0; i < parts.Length; i++)
                    cur = cur.GetOrAddChild(parts[i]);
                cur.Value = kv.Value;
            }

            var sb = new StringBuilder(16384);
            WriteJsonNode(sb, root, indent: 0);
            sb.Append('\n');
            return sb.ToString();
        }

        private static void WriteJsonNode(StringBuilder sb, JsonNode node, int indent)
        {
            sb.Append("{\n");
            for (int i = 0; i < node.Children.Count; i++)
            {
                var (k, child) = node.Children[i];
                sb.Append(' ', (indent + 1) * 2);
                sb.Append('"').Append(EscapeJson(k)).Append("\": ");
                if (child.Children.Count > 0)
                {
                    WriteJsonNode(sb, child, indent + 1);
                }
                else
                {
                    sb.Append('"').Append(EscapeJson(child.Value ?? string.Empty)).Append('"');
                }
                if (i < node.Children.Count - 1)
                    sb.Append(',');
                sb.Append('\n');
            }
            sb.Append(' ', indent * 2).Append('}');
        }

        private static string EscapeJson(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        private static bool VerifyExternalUiLocalization()
        {
            var errors = new List<string>();
            string tmpEnPath = Path.Combine(Path.GetTempPath(), $"ui_l10n_en_{Guid.NewGuid():N}.json");
            string tmpBadFmtPath = Path.Combine(Path.GetTempPath(), $"ui_l10n_badfmt_{Guid.NewGuid():N}.json");
            string tmpInvalidPath = Path.Combine(Path.GetTempPath(), $"ui_l10n_invalid_{Guid.NewGuid():N}.json");
            string tmpSavePath = Path.Combine(Path.GetTempPath(), $"ui_l10n_save_{Guid.NewGuid():N}.json");

            try
            {
                // 1. Default JSON load + 100% key coverage check
                UiLocalizationManager.Reload();
                if (!string.IsNullOrEmpty(UiLocalizationManager.LastLoadError))
                    errors.Add("Default JSON load error: " + UiLocalizationManager.LastLoadError);
                if (UiLocalizationManager.ActiveOverrideCount != UiLocalizationManager.DefaultKeyCount)
                    errors.Add($"Default JSON key mismatch: loaded={UiLocalizationManager.ActiveOverrideCount}, builtin={UiLocalizationManager.DefaultKeyCount}");
                if (UiLocalizationManager.HasNonDefaultOverrides)
                    errors.Add("Default shipped JSON should have HasNonDefaultOverrides == false");

                // 2. Open PlayableScene and audit all static TMP_Text bindings
                var scene = EditorSceneManager.OpenScene(PlayableScenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var menuInput = UnityEngine.Object.FindFirstObjectByType<SettingsMenuInputAndPlacement>(FindObjectsInactive.Include);
                var autoCtrl = UnityEngine.Object.FindFirstObjectByType<AutoTransitionController>(FindObjectsInactive.Include);
                var appCtrl = UnityEngine.Object.FindFirstObjectByType<CharacterAppearanceController>(FindObjectsInactive.Include);
                var advCtrl = UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
                var guideUi = UnityEngine.Object.FindFirstObjectByType<VrControllerGuideUi>(FindObjectsInactive.Include);

                if (menuCtrl == null || menuInput == null || autoCtrl == null || appCtrl == null || advCtrl == null || guideUi == null)
                {
                    errors.Add("Missing one or more UI controllers in MilltinaPlayableScene");
                    LogVerifyResult(errors, 0, 0);
                    return false;
                }

                // Audit zero unmapped static Japanese texts on scene menu instance
                BindStaticKeysOnSettingsMenuRoot(menuCtrl.gameObject, out int sceneBoundStatic, out List<string> sceneUnmapped);
                if (sceneUnmapped.Count > 0)
                {
                    foreach (var u in sceneUnmapped)
                        errors.Add("Unmapped static Japanese TMP in scene: " + u);
                }

                menuCtrl.InitializeState();
                advCtrl.SetCustomSaveFilePathForTesting(tmpSavePath);

                // 3. Build a complete English override JSON (testing BOTH Menu UI & VR Controller Guide UI!)
                var enMap = BuildEnglishTestOverrides();
                string enJson = BuildPrettyNestedJson("English (Test)", "en", string.Empty, "Automated verification JSON", enMap);
                File.WriteAllText(tmpEnPath, enJson, new UTF8Encoding(false));

                bool enLoaded = UiLocalizationManager.LoadFromFileForTesting(tmpEnPath);
                if (!enLoaded || !UiLocalizationManager.HasNonDefaultOverrides)
                    errors.Add("Failed to load temporary English test JSON");

                // Trigger refreshes across all controllers (also validates OnLocalizationReloaded wiring)
                menuCtrl.ApplyLocalizedLabels();
                menuInput.SendMessage("HandleLocalizationReloaded", SendMessageOptions.DontRequireReceiver);
                autoCtrl.SendMessage("HandleLocalizationReloaded", SendMessageOptions.DontRequireReceiver);
                appCtrl.SendMessage("HandleLocalizationReloaded", SendMessageOptions.DontRequireReceiver);
                advCtrl.SendMessage("HandleLocalizationReloaded", SendMessageOptions.DontRequireReceiver);

                // Verify Menu Tabs & Quit UI switched to English
                AssertTmpText(menuCtrl.transform, "Tab_0/Label", "Scene & Motion", errors);
                AssertTmpText(menuCtrl.transform, "Tab_3/Label", "Settings", errors);
                AssertTmpText(menuCtrl.transform, "QuitGameButton/ContentRow/Label", "Quit Game", errors);
                AssertTmpText(menuCtrl.transform, "QuitConfirmModal/DialogCard/ModalTitle", "Confirm Quit", errors);
                AssertTmpText(menuCtrl.transform, "Page_SceneMotion/SceneHeaderRow/Title", "Select Scene", errors);
                AssertTmpText(menuCtrl.transform, "SpeedGaugeColumn/Title", "Playback Speed", errors);
                AssertTmpText(menuCtrl.transform, "SceneBtn_2/Label", "On Lap", errors);
                AssertTmpText(menuCtrl.transform, "MotionBtn_1/ContentRow/Label", "Motion 1", errors);

                // Verify Tab 1 Auto Transition switched to English (including SpeedCurve + DualRangeSlider)
                AssertTmpText(menuCtrl.transform, "PlaylistTitle", "Playlist", errors);
                AssertTmpText(menuCtrl.transform, "LoopPill/Label", "Loop", errors);
                AssertTmpText(menuCtrl.transform, "AutoTransitionLabel", "Auto OFF", errors);
                AssertTmpText(menuCtrl.transform, "SelectedHeader", "Selected (None)", errors);
                string enCurve = SpeedCurveGraphControl.GetCurveDisplayName(SpeedCurveType.SCurve);
                if (enCurve != "S-Curve")
                    errors.Add($"SpeedCurve SCurve expected 'S-Curve', got '{enCurve}'");

                // Verify Tab 2 Character switched to English
                AssertTmpText(menuCtrl.transform, "OutfitSection/Title", "Outfit", errors);
                AssertTmpText(menuCtrl.transform, "HairstyleSection/Title", "Hairstyle", errors);
                AssertTmpText(menuCtrl.transform, "OutfitSection/PresetGrid/PresetSlot_1/Label", "Default", errors);
                AssertTmpText(menuCtrl.transform, "HairstyleSection/PresetGrid/PresetSlot_1/Label", "Default", errors);
                AssertTmpText(menuCtrl.transform, "HairstyleSection/PresetGrid/PresetSlot_2/Label", "Silky Long", errors);
                AssertTmpText(menuCtrl.transform, "BodyVariantBtn_1/Label", "Body 1", errors);
                AssertTmpText(menuCtrl.transform, "Chip_ear_cow/Label", "Cow Ears", errors);
                AssertTmpText(menuCtrl.transform, "HairColorModeBtn/ContentRow/Label", "Hair Color", errors);

                // Verify Tab 3 Advanced Settings switched to English
                AssertTmpText(menuCtrl.transform, "SaveSection/HeaderTitle", "Save", errors);
                AssertTmpText(menuCtrl.transform, "SaveSlot_1/Title", "Slot 1", errors);
                AssertTmpText(menuCtrl.transform, "SaveSlot_1/Timestamp", "Empty", errors);
                AssertTmpText(menuCtrl.transform, "QualitySection/HeaderTitle", "Quality", errors);
                AssertTmpText(menuCtrl.transform, "QualityButtonsRow/Btn_3/Label", "Ultra", errors);
                AssertTmpText(menuCtrl.transform, "DeviceRunButton/Label", "Start", errors);
                AssertTmpText(menuCtrl.transform, "DeviceSection/StatusValue", "Disconnected", errors);

                // Verify VR Controller Guide UI switched to English in BOTH Menu-Closed & Menu-Open states!
                menuInput.SetMenuOpen(false, reposition: false);
                guideUi.RefreshVisibilityAndText(force: true, vrActiveOverride: true);
                if (guideUi.LastLeftHeader != "Left Hand Guide")
                    errors.Add($"Controller Left Closed Header expected 'Left Hand Guide', got '{guideUi.LastLeftHeader}'");
                if (guideUi.LastRightHeader != "Right Hand Guide")
                    errors.Add($"Controller Right Closed Header expected 'Right Hand Guide', got '{guideUi.LastRightHeader}'");
                if (guideUi.GetLeftRowKey(0) != "Grip" || guideUi.GetLeftRowKey(1) != "Trigger")
                    errors.Add($"Controller Left Closed Keys mismatch: '{guideUi.GetLeftRowKey(0)}', '{guideUi.GetLeftRowKey(1)}'");

                menuInput.SetMenuOpen(true, reposition: false);
                guideUi.RefreshVisibilityAndText(force: true, vrActiveOverride: true);
                if (guideUi.LastLeftHeader != "Left Hand (Menu)")
                    errors.Add($"Controller Left Open Header expected 'Left Hand (Menu)', got '{guideUi.LastLeftHeader}'");
                if (guideUi.LastRightHeader != "Right Hand (Menu)")
                    errors.Add($"Controller Right Open Header expected 'Right Hand (Menu)', got '{guideUi.LastRightHeader}'");
                if (guideUi.GetLeftRowKey(2) != "Stick Click")
                    errors.Add($"Controller Left Open Row2 Key expected 'Stick Click', got '{guideUi.GetLeftRowKey(2)}'");

                // 4. Verify graceful fallback on broken format placeholder & invalid JSON syntax (zero exceptions!)
                File.WriteAllText(tmpBadFmtPath, "{ \"advanced\": { \"save\": { \"slot_title_format\": \"Broken {9}\" } } }", new UTF8Encoding(false));
                UiLocalizationManager.LoadFromFileForTesting(tmpBadFmtPath);
                string safeFmt = UiLocalizationManager.Format("advanced.save.slot_title_format", "スロット {0}", 2);
                if (safeFmt != "スロット 2")
                    errors.Add($"Malformed format fallback failed: got '{safeFmt}'");
                string missingFallback = UiLocalizationManager.Get("menu.tabs.scene_motion", "fallback");
                if (missingFallback != "シーン・モーション")
                    errors.Add($"Missing key fallback failed: got '{missingFallback}'");

                File.WriteAllText(tmpInvalidPath, "{ this is not valid json", new UTF8Encoding(false));
                bool badOk = UiLocalizationManager.LoadFromFileForTesting(tmpInvalidPath);
                if (badOk)
                    errors.Add("Malformed JSON unexpectedly reported success");
                if (UiLocalizationManager.Get("menu.tabs.character") != "キャラクター")
                    errors.Add("Malformed JSON did not fall back cleanly to built-in defaults");

                // 5. Restore default Japanese JSON and verify clean restoration
                UiLocalizationManager.Reload();
                menuCtrl.ApplyLocalizedLabels();
                guideUi.RefreshVisibilityAndText(force: true, vrActiveOverride: true);
                AssertTmpText(menuCtrl.transform, "Tab_0/Label", "シーン・モーション", errors);
                if (guideUi.LastLeftHeader != "左手操作（メニュー中）" && guideUi.LastLeftHeader != "左手操作ガイド")
                    errors.Add($"Controller Left Header failed Japanese restore: '{guideUi.LastLeftHeader}'");

                LogVerifyResult(errors, sceneBoundStatic, enMap.Count);
                return errors.Count == 0;
            }
            finally
            {
                UiLocalizationManager.Reload();
                TryDeleteFile(tmpEnPath);
                TryDeleteFile(tmpBadFmtPath);
                TryDeleteFile(tmpInvalidPath);
                TryDeleteFile(tmpSavePath);
            }
        }

        private static void AssertTmpText(Transform root, string pathSuffix, string expected, List<string> errors)
        {
            TMP_Text[] tmps = root.GetComponentsInChildren<TMP_Text>(includeInactive: true);
            for (int i = 0; i < tmps.Length; i++)
            {
                string rel = GetRelativePath(root, tmps[i].transform);
                if (rel.EndsWith("/" + pathSuffix, StringComparison.Ordinal))
                {
                    if (!string.Equals(tmps[i].text, expected, StringComparison.Ordinal))
                        errors.Add($"Text mismatch at '{rel}': expected '{expected}', got '{tmps[i].text}'");
                    return;
                }
            }
            errors.Add($"Could not find TMP_Text ending with '/{pathSuffix}'");
        }

        private static Dictionary<string, string> BuildEnglishTestOverrides()
        {
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "menu.tabs.scene_motion", "Scene & Motion" },
                { "menu.tabs.auto_transition", "Auto Transition" },
                { "menu.tabs.character", "Character" },
                { "menu.tabs.advanced", "Settings" },
                { "menu.footer.vr_badge", "L" },
                { "menu.footer.vr_hint", "Click Left Stick to Close" },
                { "menu.footer.pc_badge", "Tab" },
                { "menu.footer.pc_hint", "Press Tab / Esc to Close" },
                { "menu.quit.button", "Quit Game" },
                { "menu.quit.modal_title", "Confirm Quit" },
                { "menu.quit.modal_prompt", "Exit the game?" },
                { "menu.quit.cancel", "Cancel" },
                { "menu.quit.confirm", "Quit" },
                { "scene_motion.scene_header", "Select Scene" },
                { "scene_motion.motion_header", "Select Motion" },
                { "scene_motion.speed_header", "Playback Speed" },
                { "scene_motion.reset", "Reset" },
                { "scene_motion.motion_format", "Motion {0}" },
                { "scene_motion.scenes.Scene_Kneel", "Kneeling" },
                { "scene_motion.scenes.Scene_Kneel_NSeries", "Kneeling B" },
                { "scene_motion.scenes.Scene_Lap", "On Lap" },
                { "scene_motion.scenes.Scene_AllFours", "All Fours" },
                { "scene_motion.scenes.Scene_Supine", "Supine" },
                { "auto_transition.playlist_title", "Playlist" },
                { "auto_transition.loop", "Loop" },
                { "auto_transition.shuffle", "Shuffle" },
                { "auto_transition.auto_on", "Auto ON" },
                { "auto_transition.auto_off", "Auto OFF" },
                { "auto_transition.selected_none", "Selected (None)" },
                { "auto_transition.range_bpm_format", "{0} - {1} BPM" },
                { "auto_transition.range_sec_format", "{0} - {1} s" },
                { "auto_transition.curves.s_curve", "S-Curve" },
                { "character.outfit_header", "Outfit" },
                { "character.hair_header", "Hairstyle" },
                { "character.outfits.0", "Default" },
                { "character.hairs.0", "Default" },
                { "character.hairs.1", "Silky Long" },
                { "character.body_variants.0", "Body 1" },
                { "character.parts.ear_cow", "Cow Ears" },
                { "character.hair_color", "Hair Color" },
                { "character.eye_color", "Eye Color" },
                { "advanced.save.header", "Save" },
                { "advanced.save.slot_title_format", "Slot {0}" },
                { "advanced.save.empty", "Empty" },
                { "advanced.quality.header", "Quality" },
                { "advanced.quality.very_high", "Ultra" },
                { "advanced.device.run_start", "Start" },
                { "advanced.device.status_disconnected", "Disconnected" },
                { "controller.left.menu_open.header", "Left Hand (Menu)" },
                { "controller.left.menu_open.row0_key", "Grip" },
                { "controller.left.menu_open.row0_desc", "Grab & Move Menu" },
                { "controller.left.menu_open.row1_key", "Trigger" },
                { "controller.left.menu_open.row1_desc", "Select UI" },
                { "controller.left.menu_open.row2_key", "Stick Click" },
                { "controller.left.menu_open.row2_desc", "Close Menu" },
                { "controller.left.menu_closed.header", "Left Hand Guide" },
                { "controller.left.menu_closed.row0_key", "Grip" },
                { "controller.left.menu_closed.row0_desc", "Grab & Move Space" },
                { "controller.left.menu_closed.row1_key", "Trigger" },
                { "controller.left.menu_closed.row1_desc", "10s Climax / 2x Instant" },
                { "controller.right.menu_open.header", "Right Hand (Menu)" },
                { "controller.right.menu_closed.header", "Right Hand Guide" }
            };
        }

        private static void LogVerifyResult(List<string> errors, int boundStatic, int enTested)
        {
            bool ok = errors.Count == 0;
            foreach (var e in errors)
                Debug.LogError("UI_L10N_VERIFY_ERR: " + e);
            Debug.Log($"UI_L10N_VERIFY_DIAG: ok={ok} boundStatic={boundStatic} defaultKeys={UiLocalizationManager.DefaultKeyCount} enTestedKeys={enTested} errors={errors.Count}");
            Debug.Log($"RESULT_JSON: {{\"ok\":{(ok ? "true" : "false")},\"boundStatic\":{boundStatic},\"defaultKeys\":{UiLocalizationManager.DefaultKeyCount},\"enTestedKeys\":{enTested},\"errors\":{errors.Count}}}");
        }

        private static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
#endif
