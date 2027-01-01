#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRGame.Lipsync;
using VRGame.UI;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Reusable editor pipeline tool for external JSON UI localization &amp; separate voice subtitles:
    ///   - Injects/updates Tab 3 Language Dropdown + Subtitle Toggle UI on SettingsMenuUI.prefab
    ///   - Binds UiLocalizedText keys onto all static TMP_Text labels inside SettingsMenuUI.prefab
    ///   - Wires VoiceSubtitleHud into MilltinaPlayableScene.unity (PC bottom-center + VR ZTest-Always overlay)
    ///   - Exports Assets/StreamingAssets/Localization/ja.json and subtitles/ja.json
    ///   - Verifies multi-language dropdown switching, separate subtitle JSON (simple 1-clip = 1-string),
    ///     global auto-save persistence &amp; save-slot isolation, section spacing, and Quest-only override policy.
    /// </summary>
    public static class UiLocalizationSetupTool
    {
        private const string SettingsMenuPrefabPath = "Assets/UI/Prefabs/SettingsMenuUI.prefab";
        private const string PlayableScenePath = "Assets/Scenes/MilltinaPlayableScene.unity";
        private const string DefaultJsonAssetPath = "Assets/StreamingAssets/Localization/ja.json";
        private const string LegacyUiTextJsonAssetPath = "Assets/StreamingAssets/Localization/ui_text.json";
        private const string DefaultSubtitleJsonAssetPath = "Assets/StreamingAssets/Localization/subtitles/ja.json";

        [MenuItem("Tools/VR Pipeline/Bind UI Localization, Language Dropdown & Subtitles")]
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
            // Remove legacy single-file ui_text.json cleanly so ja.json is the canonical default
            string legacyFullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", LegacyUiTextJsonAssetPath));
            if (File.Exists(legacyFullPath))
            {
                AssetDatabase.DeleteAsset(LegacyUiTextJsonAssetPath);
            }

            WriteDefaultJsonToStreamingAssets();
            WriteDefaultSubtitleJsonToStreamingAssets();

            int boundCount = 0;
            bool langUiWired = false;
            List<string> unmapped = new List<string>();
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(SettingsMenuPrefabPath);
            if (prefabRoot == null)
            {
                Debug.LogError($"UI_L10N_BIND_ERR: Failed to load prefab '{SettingsMenuPrefabPath}'.");
                return false;
            }
            try
            {
                langUiWired = SettingsUiSetupTool.EnsureLanguageAndSubtitleUiOnSettingsMenuPrefab(prefabRoot);
                var prefabMenuCtrl = prefabRoot.GetComponent<SettingsMenuController>();
                if (prefabMenuCtrl != null)
                {
                    prefabMenuCtrl.EditorSetInitialSceneAndMotion(2, 0); // 膝上 + モーション 1
                    EditorUtility.SetDirty(prefabMenuCtrl);
                }
                var prefabAdvCtrl = prefabRoot.GetComponent<AdvancedSettingsController>();
                if (prefabAdvCtrl != null)
                {
                    prefabAdvCtrl.RefreshAllVisuals();
                    EditorUtility.SetDirty(prefabAdvCtrl);
                }
                BindStaticKeysOnSettingsMenuRoot(prefabRoot, out boundCount, out unmapped);
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, SettingsMenuPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }

            // Ensure VoiceSubtitleHud is wired in MilltinaPlayableScene.unity
            bool subtitleHudWired = EnsureVoiceSubtitleHudInPlayableScene();

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            bool jaExists = File.Exists(Path.GetFullPath(Path.Combine(Application.dataPath, "..", DefaultJsonAssetPath)));
            bool subExists = File.Exists(Path.GetFullPath(Path.Combine(Application.dataPath, "..", DefaultSubtitleJsonAssetPath)));
            bool ok = langUiWired && subtitleHudWired && boundCount >= 50 && unmapped.Count == 0 && jaExists && subExists;
            foreach (string u in unmapped)
                Debug.LogError("UI_L10N_UNMAPPED_STATIC_TMP: " + u);

            Debug.Log(
                $"UI_L10N_BIND_DIAG: ok={ok} langUiWired={langUiWired} subtitleHudWired={subtitleHudWired} " +
                $"boundStaticKeys={boundCount} unmappedStatic={unmapped.Count} defaultKeys={UiLocalizationManager.DefaultKeyCount} " +
                $"subtitleClipKeys={VoiceSubtitleManager.CanonicalVoiceClipIds.Length}");
            Debug.Log(
                $"RESULT_JSON: {{\"ok\":{(ok ? "true" : "false")},\"langUiWired\":{(langUiWired ? "true" : "false")},\"subtitleHudWired\":{(subtitleHudWired ? "true" : "false")},\"boundStaticKeys\":{boundCount},\"unmappedStatic\":{unmapped.Count},\"defaultKeys\":{UiLocalizationManager.DefaultKeyCount},\"subtitleClipKeys\":{VoiceSubtitleManager.CanonicalVoiceClipIds.Length}}}");
            return ok;
        }

        private static bool EnsureVoiceSubtitleHudInPlayableScene()
        {
            var scene = EditorSceneManager.OpenScene(PlayableScenePath, OpenSceneMode.Single);
            if (!scene.IsValid()) return false;

            Camera mainCam = Camera.main;
            if (mainCam == null)
            {
                var xrRig = GameObject.Find("XR_Origin_HybridRig");
                if (xrRig != null) mainCam = xrRig.GetComponentInChildren<Camera>(true);
            }
            var faceCtrl = UnityEngine.Object.FindFirstObjectByType<CharacterFaceExpressionController>(FindObjectsInactive.Include);
            var advCtrl = UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            if (menuCtrl != null)
            {
                menuCtrl.EditorSetInitialSceneAndMotion(2, 0); // Ensure scene instance has no stale override (膝上 + モーション 1)
                EditorUtility.SetDirty(menuCtrl);
            }
            TMP_FontAsset medFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/UI/Fonts/NotoSansJP-Medium SDF.asset");
            Material vrGraphicMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/UI/Materials/SettingsMenu_VrOverlayDefault.mat");
            Material vrTmpMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/UI/Materials/NotoSansJP-Medium_SDF_VrOverlay.mat");

            VoiceSubtitleHud subHud = UnityEngine.Object.FindFirstObjectByType<VoiceSubtitleHud>(FindObjectsInactive.Include);
            if (subHud == null)
            {
                var hudGo = new GameObject("VoiceSubtitleHud");
                subHud = hudGo.AddComponent<VoiceSubtitleHud>();
            }
            subHud.EditorBindReferences(mainCam, faceCtrl, advCtrl, medFont, vrGraphicMat, vrTmpMat);
            EditorUtility.SetDirty(subHud);
            EditorSceneManager.MarkSceneDirty(scene);
            return EditorSceneManager.SaveScene(scene);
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
                string key = ResolveStaticKeyForPath(relPath);
                if (!string.IsNullOrEmpty(key))
                {
                    var loc = tmp.GetComponent<UiLocalizedText>();
                    if (loc == null) loc = tmp.gameObject.AddComponent<UiLocalizedText>();
                    loc.SetKey(key, autoFit: true);
                    EditorUtility.SetDirty(loc);
                    boundCount++;
                    continue;
                }

                if (ContainsJapanese(tmp.text) && !IsKnownDynamicTmpPath(relPath))
                {
                    unmappedStaticPaths.Add($"{relPath} => \"{tmp.text}\"");
                }
            }
        }

        private static string ResolveStaticKeyForPath(string relPath)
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
                if (p.EndsWith("/PartnerDisplaySection/HeaderTitle", StringComparison.Ordinal)) return "advanced.partner_display.header";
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
                if (p.EndsWith("/LanguageSection/HeaderTitle", StringComparison.Ordinal)) return "advanced.language.header";
                if (p.EndsWith("/LanguageSection/LanguageLabel", StringComparison.Ordinal)) return "advanced.language.language_label";
                if (p.EndsWith("/LanguageSection/SubtitleLabel", StringComparison.Ordinal)) return "advanced.language.subtitle_label";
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
                || p.Contains("/LanguageDropdownButton/")
                || p.Contains("/LanguageOptionTemplate/")
                || p.Contains("/LanguageOption_")
                || p.Contains("/PartnerDisplayDropdownButton/")
                || p.Contains("/PartnerDisplayOption_")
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

        public static void WriteDefaultJsonToStreamingAssets()
        {
            string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", DefaultJsonAssetPath));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));

            var defaults = UiLocalizationManager.GetBuiltinDefaults();
            string json = BuildPrettyNestedJson(
                languageName: UiLocalizationManager.DefaultLanguageName,
                languageCode: UiLocalizationManager.DefaultLanguageCode,
                fontFile: string.Empty,
                notes: "UTF-8で編集・保存してください。別言語を追加する場合はこのファイルをコピーして en.json のように別名保存し、meta.languageName / meta.languageCode を書き換えてください。",
                entries: defaults);

            File.WriteAllText(fullPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            Debug.Log($"UI_L10N_JSON_WRITTEN: path='{DefaultJsonAssetPath}' keys={defaults.Count}");
        }

        public static void WriteDefaultSubtitleJsonToStreamingAssets()
        {
            string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", DefaultSubtitleJsonAssetPath));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));

            // Preserve any existing user-authored subtitle lines in subtitles/ja.json, and fill empty entries
            // from assets_raw/audio_jp/ja.json if present (read-only source), so running BindAndGenerate never wipes text!
            var existingMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string speakerName = string.Empty;
            if (File.Exists(fullPath))
                VoiceSubtitleManager.TryParseSubtitleFileToDictionary(fullPath, existingMap, out speakerName);

            string rawSourcePath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "assets_raw", "audio_jp", "ja.json"));
            if (File.Exists(rawSourcePath))
            {
                var rawMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (VoiceSubtitleManager.TryParseSubtitleFileToDictionary(rawSourcePath, rawMap, out string rawSpeaker))
                {
                    if (string.IsNullOrEmpty(speakerName) && !string.IsNullOrEmpty(rawSpeaker))
                        speakerName = rawSpeaker;
                    foreach (var kv in rawMap)
                    {
                        if (!string.IsNullOrEmpty(kv.Value) &&
                            (!existingMap.TryGetValue(kv.Key, out string cur) || string.IsNullOrEmpty(cur)))
                        {
                            existingMap[kv.Key] = kv.Value;
                        }
                    }
                }
            }

            int populatedCount = 0;
            var sb = new StringBuilder(4096);
            sb.Append("{\n");
            sb.Append("  \"meta\": {\n");
            sb.Append("    \"languageName\": \"日本語\",\n");
            sb.Append("    \"languageCode\": \"ja\",\n");
            sb.Append("    \"speakerName\": \"").Append(EscapeJson(speakerName ?? string.Empty)).Append("\",\n");
            sb.Append("    \"notes\": \"各ボイスクリップIDに対応する字幕テキストを記入してください。空文字\\\"\\\"のクリップは字幕を表示しません。\"\n");
            sb.Append("  },\n");
            sb.Append("  \"subtitles\": {\n");
            string[] clipIds = VoiceSubtitleManager.CanonicalVoiceClipIds;
            for (int i = 0; i < clipIds.Length; i++)
            {
                string val = existingMap.TryGetValue(clipIds[i], out string found) && found != null ? found : string.Empty;
                if (!string.IsNullOrEmpty(val)) populatedCount++;
                sb.Append("    \"").Append(EscapeJson(clipIds[i])).Append("\": \"").Append(EscapeJson(val)).Append('"');
                if (i < clipIds.Length - 1) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append("  }\n");
            sb.Append("}\n");

            File.WriteAllText(fullPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            Debug.Log($"VOICE_SUB_JSON_WRITTEN: path='{DefaultSubtitleJsonAssetPath}' clips={clipIds.Length} populated={populatedCount}");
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
                    WriteJsonNode(sb, child, indent + 1);
                else
                    sb.Append('"').Append(EscapeJson(child.Value ?? string.Empty)).Append('"');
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
            string tmpLocDir = Path.Combine(Path.GetTempPath(), $"ui_l10n_dir_{Guid.NewGuid():N}");
            string tmpSubDir = Path.Combine(tmpLocDir, UiLocalizationManager.SubtitlesFolderName);
            string tmpBadFmtPath = Path.Combine(Path.GetTempPath(), $"ui_l10n_badfmt_{Guid.NewGuid():N}.json");
            string tmpInvalidPath = Path.Combine(Path.GetTempPath(), $"ui_l10n_invalid_{Guid.NewGuid():N}.json");
            string tmpSavePath = Path.Combine(Path.GetTempPath(), $"ui_l10n_save_{Guid.NewGuid():N}.json");

            try
            {
                // 1. Verify default shipped ja.json + subtitles/ja.json & non-Quest default-only rule
                if (UiLocalizationManager.IsQuestExternalOverrideEnabled())
                    errors.Add("Non-Quest Editor/PC build must NOT enable Quest external override");

                UiLocalizationManager.SetTestLocalizationDirectoryOverride(null);
                if (!string.IsNullOrEmpty(UiLocalizationManager.LastLoadError))
                    errors.Add("Default ja.json load error: " + UiLocalizationManager.LastLoadError);
                if (UiLocalizationManager.ActiveOverrideCount != UiLocalizationManager.DefaultKeyCount)
                    errors.Add($"Default ja.json key mismatch: loaded={UiLocalizationManager.ActiveOverrideCount}, builtin={UiLocalizationManager.DefaultKeyCount}");
                if (UiLocalizationManager.HasNonDefaultOverrides)
                    errors.Add("Default shipped ja.json should have HasNonDefaultOverrides == false");
                if (VoiceSubtitleManager.LoadedClipEntryCount != VoiceSubtitleManager.CanonicalVoiceClipIds.Length)
                    errors.Add($"Default subtitles/ja.json count mismatch: loaded={VoiceSubtitleManager.LoadedClipEntryCount}, expected={VoiceSubtitleManager.CanonicalVoiceClipIds.Length}");
                if (string.IsNullOrWhiteSpace(VoiceSubtitleManager.GetSubtitleText("normal_1")))
                    errors.Add("Default subtitles/ja.json expected non-empty subtitle text for 'normal_1'");
                for (int ci = 0; ci < VoiceSubtitleManager.CanonicalVoiceClipIds.Length; ci++)
                {
                    if (VoiceSubtitleManager.IsIdlingClipId(VoiceSubtitleManager.CanonicalVoiceClipIds[ci]))
                        errors.Add($"Idling clip should not be in CanonicalVoiceClipIds: '{VoiceSubtitleManager.CanonicalVoiceClipIds[ci]}'");
                }

                // 2. Open PlayableScene and audit all controllers + VoiceSubtitleHud + static bindings
                var scene = EditorSceneManager.OpenScene(PlayableScenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var menuInput = UnityEngine.Object.FindFirstObjectByType<SettingsMenuInputAndPlacement>(FindObjectsInactive.Include);
                var autoCtrl = UnityEngine.Object.FindFirstObjectByType<AutoTransitionController>(FindObjectsInactive.Include);
                var appCtrl = UnityEngine.Object.FindFirstObjectByType<CharacterAppearanceController>(FindObjectsInactive.Include);
                var advCtrl = UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
                var guideUi = UnityEngine.Object.FindFirstObjectByType<VrControllerGuideUi>(FindObjectsInactive.Include);
                var subHud = UnityEngine.Object.FindFirstObjectByType<VoiceSubtitleHud>(FindObjectsInactive.Include);
                var faceCtrl = UnityEngine.Object.FindFirstObjectByType<CharacterFaceExpressionController>(FindObjectsInactive.Include);

                if (menuCtrl == null || menuInput == null || autoCtrl == null || appCtrl == null || advCtrl == null || guideUi == null || subHud == null || faceCtrl == null)
                {
                    errors.Add("Missing one or more required UI/Subtitle/Face controllers in MilltinaPlayableScene");
                    LogVerifyResult(errors, 0, 0);
                    return false;
                }

                BindStaticKeysOnSettingsMenuRoot(menuCtrl.gameObject, out int sceneBoundStatic, out List<string> sceneUnmapped);
                foreach (var u in sceneUnmapped)
                    errors.Add("Unmapped static Japanese TMP in scene: " + u);

                menuCtrl.TryAutoBindCharacterTargets();
                menuCtrl.InitializeState();
                // Verify Game Startup Defaults: Scene 2 (膝上), Motion 1 (slot 0), Default Outfit with Hairpin OFF, Brightness 2!
                if (menuCtrl.ActiveSceneIndex != 2 || menuCtrl.ActiveMotionSlotIndex != 0)
                    errors.Add($"Startup scene/motion mismatch: expected scene=2(膝上) motion=0(モーション 1), got scene={menuCtrl.ActiveSceneIndex} motion={menuCtrl.ActiveMotionSlotIndex}");
                if (advCtrl.BrightnessLevel != 2)
                    errors.Add($"Startup brightness mismatch: expected 2, got {advCtrl.BrightnessLevel}");
                if (appCtrl.ActiveOutfitPresetIndex != 0)
                    errors.Add($"Startup outfit preset mismatch: expected 0 (Default), got {appCtrl.ActiveOutfitPresetIndex}");
                if (appCtrl.IsOutfitPartEnabledById("hairpin"))
                    errors.Add("Startup default outfit 'hairpin' expected OFF, got ON");
                Transform hatMeshTf = null;
                foreach (Transform t in faceCtrl.GetComponentsInChildren<Transform>(true))
                {
                    if (string.Equals(t.name, "Milltina_cloth_hat", StringComparison.OrdinalIgnoreCase))
                    {
                        hatMeshTf = t;
                        break;
                    }
                }
                if (hatMeshTf == null)
                    errors.Add("Could not find Milltina_cloth_hat on character");
                else if (hatMeshTf.gameObject.activeSelf)
                    errors.Add("Startup Milltina_cloth_hat expected inactive, got active");
                else
                {
                    // Confirm hairpin chip still toggles ON and back OFF cleanly!
                    appCtrl.ToggleOutfitPartById("hairpin");
                    if (!hatMeshTf.gameObject.activeSelf || !appCtrl.IsOutfitPartEnabledById("hairpin"))
                        errors.Add("Toggling default outfit 'hairpin' ON failed");
                    appCtrl.ToggleOutfitPartById("hairpin");
                    if (hatMeshTf.gameObject.activeSelf || appCtrl.IsOutfitPartEnabledById("hairpin"))
                        errors.Add("Toggling default outfit 'hairpin' back OFF failed");
                }
                if (!appCtrl.IsOutfitPartEnabledById("socks"))
                    errors.Add("Startup default outfit 'socks' should remain ON");

                advCtrl.SetCustomSaveFilePathForTesting(tmpSavePath);

                // Verify spacious DeviceSection & LanguageSection sizes + normal card gap + enlarged fonts
                if (advCtrl.DeviceSectionRect != null && advCtrl.LanguageSectionRect != null)
                {
                    float devH = advCtrl.DeviceSectionRect.sizeDelta.y;
                    float langH = advCtrl.LanguageSectionRect.sizeDelta.y;
                    float devBottomY = advCtrl.DeviceSectionRect.anchoredPosition.y - devH;
                    float langTopY = advCtrl.LanguageSectionRect.anchoredPosition.y;
                    float sectionGapPx = devBottomY - langTopY;
                    if (devH < 160f)
                        errors.Add($"DeviceSection height too small: {devH:F1}px (expected >= 160px)");
                    if (langH < 140f)
                        errors.Add($"LanguageSection height too small: {langH:F1}px (expected >= 140px)");
                    if (sectionGapPx < 8f || sectionGapPx > 18f)
                        errors.Add($"DeviceSection <-> LanguageSection gap expected normal 8..18px, got {sectionGapPx:F1}px");

                    TMP_Text devStatusTmp = advCtrl.DeviceSectionRect.Find("StatusPrefix")?.GetComponent<TMP_Text>();
                    TMP_Text langLblTmp = advCtrl.LanguageSectionRect.Find("LanguageLabel")?.GetComponent<TMP_Text>();
                    if (devStatusTmp == null || devStatusTmp.fontSize < 20f)
                        errors.Add($"DeviceSection fontSize expected >= 20, got {devStatusTmp?.fontSize}");
                    if (langLblTmp == null || langLblTmp.fontSize < 20f)
                        errors.Add($"LanguageSection fontSize expected >= 20, got {langLblTmp?.fontSize}");
                }
                else
                {
                    errors.Add("Missing DeviceSectionRect or LanguageSectionRect on AdvancedSettingsController");
                }

                // 3. Prepare isolated temp Localization folder with BOTH ja.json + en.json AND subtitles/ja.json + subtitles/en.json
                Directory.CreateDirectory(tmpSubDir);
                File.Copy(Path.GetFullPath(Path.Combine(Application.dataPath, "..", DefaultJsonAssetPath)), Path.Combine(tmpLocDir, "ja.json"), overwrite: true);
                var enMap = BuildEnglishTestOverrides();
                File.WriteAllText(Path.Combine(tmpLocDir, "en.json"), BuildPrettyNestedJson("English", "en", string.Empty, "Test EN", enMap), new UTF8Encoding(false));

                File.WriteAllText(Path.Combine(tmpSubDir, "ja.json"),
                    "{\n" +
                    "  \"meta\": { \"languageName\": \"日本語\", \"languageCode\": \"ja\", \"speakerName\": \"\" },\n" +
                    "  \"subtitles\": {\n" +
                    "    \"normal_1\": \"日本語ノーマル字幕テスト\",\n" +
                    "    \"change_1\": \"日本語チェンジ字幕\",\n" +
                    "    \"continue_1\": \"\",\n" +
                    "    \"idling_1\": \"SHOULD_NEVER_DISPLAY\",\n" +
                    "    \"n_idling_1\": \"SHOULD_NEVER_DISPLAY_N\"\n" +
                    "  }\n" +
                    "}\n", new UTF8Encoding(false));

                File.WriteAllText(Path.Combine(tmpSubDir, "en.json"),
                    "{\n" +
                    "  \"meta\": { \"languageName\": \"English\", \"languageCode\": \"en\", \"speakerName\": \"Milltina\" },\n" +
                    "  \"subtitles\": {\n" +
                    "    \"normal_1\": \"English Normal Line\",\n" +
                    "    \"change_1\": \"English Change Line\",\n" +
                    "    \"continue_1\": \"\",\n" +
                    "    \"idling_1\": \"SHOULD_NEVER_DISPLAY\",\n" +
                    "    \"n_idling_1\": \"SHOULD_NEVER_DISPLAY_N\"\n" +
                    "  }\n" +
                    "}\n", new UTF8Encoding(false));

                UiLocalizationManager.SetTestLocalizationDirectoryOverride(tmpLocDir);
                if (UiLocalizationManager.AvailableLanguages.Count != 2)
                    errors.Add($"Expected 2 discovered languages (ja, en), got {UiLocalizationManager.AvailableLanguages.Count}");

                // 4. Test Tab 3 Inline Language Pulldown (drops directly below button with matching width, NO modal dialog)
                //    Save Slot 1 first while JA/subtitles=true, then switch to EN/subtitles=false,
                //    verify Save Slot load NEVER overwrites global Language/Subtitle settings, AND disk reload restores them!
                advCtrl.SelectSaveSlot(0);
                advCtrl.RequestSaveSelectedSlot(); // Saves Slot 1 while default JA + subtitles ON

                if (advCtrl.LanguageDropdownChevronText != "▼")
                    errors.Add($"Closed dropdown chevron expected '▼', got '{advCtrl.LanguageDropdownChevronText}'");

                advCtrl.ToggleLanguageDropdown();
                if (!advCtrl.IsLanguageDropdownOpen)
                    errors.Add("Language inline pulldown failed to open");
                if (advCtrl.LanguageDropdownChevronText != "▲")
                    errors.Add($"Open dropdown chevron expected '▲', got '{advCtrl.LanguageDropdownChevronText}'");
                if (advCtrl.LanguageDropdownPanelRect == null || advCtrl.LanguageDropdownButtonRect == null)
                {
                    errors.Add("Missing LanguageDropdownPanelRect or LanguageDropdownButtonRect");
                }
                else
                {
                    // Verify inline pulldown matches trigger button width & drops immediately below button (NOT centered modal)
                    float widthDiff = Mathf.Abs(advCtrl.LanguageDropdownPanelRect.sizeDelta.x - advCtrl.LanguageDropdownButtonRect.rect.width);
                    if (advCtrl.LanguageDropdownButtonRect.rect.width > 1f && widthDiff > 4f)
                        errors.Add($"Pulldown width mismatch: panel={advCtrl.LanguageDropdownPanelRect.sizeDelta.x:F1}, button={advCtrl.LanguageDropdownButtonRect.rect.width:F1}");
                    if (advCtrl.LanguageDropdownPanelRect.Find("ModalTitle") != null || advCtrl.LanguageDropdownPanelRect.Find("CloseButton") != null)
                        errors.Add("Language pulldown should not contain modal window title/close chrome");
                }

                advCtrl.SelectLanguage("en");
                if (advCtrl.IsLanguageDropdownOpen)
                    errors.Add("Language pulldown should close after SelectLanguage");
                if (advCtrl.LanguageDropdownChevronText != "▼")
                    errors.Add($"Closed dropdown chevron after select expected '▼', got '{advCtrl.LanguageDropdownChevronText}'");
                if (!string.Equals(advCtrl.ActiveLanguageCode, "en", StringComparison.OrdinalIgnoreCase))
                    errors.Add($"Expected ActiveLanguageCode='en', got '{advCtrl.ActiveLanguageCode}'");

                menuCtrl.ApplyLocalizedLabels();
                menuInput.SendMessage("HandleLocalizationReloaded", SendMessageOptions.DontRequireReceiver);
                autoCtrl.SendMessage("HandleLocalizationReloaded", SendMessageOptions.DontRequireReceiver);
                appCtrl.SendMessage("HandleLocalizationReloaded", SendMessageOptions.DontRequireReceiver);
                advCtrl.SendMessage("HandleLocalizationReloaded", SendMessageOptions.DontRequireReceiver);

                AssertTmpText(menuCtrl.transform, "Tab_0/Label", "Scene & Motion", errors);
                AssertTmpText(menuCtrl.transform, "Tab_3/Label", "Settings", errors);
                AssertTmpText(menuCtrl.transform, "QuitGameButton/ContentRow/Label", "Quit Game", errors);
                AssertTmpText(menuCtrl.transform, "SceneBtn_2/Label", "On Lap", errors);
                AssertTmpText(menuCtrl.transform, "MotionBtn_1/ContentRow/Label", "Lap Slow", errors);
                AssertTmpText(menuCtrl.transform, "MotionBtn_2/ContentRow/Label", "Lap Medium", errors);
                if (menuCtrl.GetLocalizedMotionDisplayName(0, 0) != "Kneel Slow")
                    errors.Add($"Per-scene motion name scene 0 slot 0 expected 'Kneel Slow', got '{menuCtrl.GetLocalizedMotionDisplayName(0, 0)}'");
                if (menuCtrl.GetLocalizedMotionDisplayName(2, 2) != "Motion 3")
                    errors.Add($"Fallback motion_format scene 2 slot 2 expected 'Motion 3', got '{menuCtrl.GetLocalizedMotionDisplayName(2, 2)}'");
                AssertTmpText(menuCtrl.transform, "LanguageSection/HeaderTitle", "Language & Subtitles", errors);
                AssertTmpText(menuCtrl.transform, "LanguageDropdownButton/ValueLabel", "English", errors);
                AssertTmpText(menuCtrl.transform, "SaveSlot_1/Title", "Slot 1", errors);
                AssertTmpText(menuCtrl.transform, "SaveSlot_2/Timestamp", "Empty", errors);
                AssertTmpText(menuCtrl.transform, "QualityButtonsRow/Btn_3/Label", "Ultra", errors);
                // Default Outfit uses 'character.parts.cap' ("Cap"), while Lunabelle uses 'character.parts.hairpin' ("Hairpin")
                AssertTmpText(menuCtrl.transform, "Chip_hairpin/Label", "Cap", errors);
                appCtrl.SelectOutfitPreset(1);
                AssertTmpText(menuCtrl.transform, "Chip_hairpin/Label", "Hairpin", errors);
                appCtrl.SelectOutfitPreset(0);
                AssertTmpText(menuCtrl.transform, "Chip_hairpin/Label", "Cap", errors);

                menuInput.SetMenuOpen(false, reposition: false);
                guideUi.RefreshVisibilityAndText(force: true, vrActiveOverride: true);
                if (guideUi.LastLeftHeader != "Left Hand Guide" || guideUi.GetLeftRowKey(0) != "Grip")
                    errors.Add($"Controller Left Closed mismatch: '{guideUi.LastLeftHeader}' / '{guideUi.GetLeftRowKey(0)}'");

                // Verify GlobalSettingsRecord auto-saved BOTH languageCode='en' AND subtitlesEnabled=false,
                // survives Save Slot 1 Load, AND restores cleanly on simulated restart!
                advCtrl.SetSubtitlesEnabled(false);
                if (!advCtrl.LoadSelectedSlot())
                    errors.Add("Failed to load Save Slot 1 during global-settings isolation check");
                if (!string.Equals(advCtrl.ActiveLanguageCode, "en", StringComparison.OrdinalIgnoreCase) || advCtrl.SubtitlesEnabled)
                    errors.Add($"LoadSelectedSlot clobbered global language/subtitle settings: lang='{advCtrl.ActiveLanguageCode}' sub={advCtrl.SubtitlesEnabled}");

                if (!AdvancedSettingsController.TryReadPersistedLanguageCode(out string peekLang, tmpSavePath) ||
                    !string.Equals(peekLang, "en", StringComparison.OrdinalIgnoreCase))
                    errors.Add($"TryReadPersistedLanguageCode expected 'en', got '{peekLang}'");

                advCtrl.SetCustomSaveFilePathForTesting(tmpSavePath);
                if (!string.Equals(advCtrl.ActiveLanguageCode, "en", StringComparison.OrdinalIgnoreCase) || advCtrl.SubtitlesEnabled)
                    errors.Add($"Persisted global reload mismatch: lang='{advCtrl.ActiveLanguageCode}' sub={advCtrl.SubtitlesEnabled}");

                // Re-enable subtitles for HUD visibility tests (also auto-saves true)
                advCtrl.SetSubtitlesEnabled(true);

                // 5. Verify separate Voice Subtitle JSON (simple 1-clip=1-string) + PC/VR HUD + Empty Clip Hide + Live Toggle OFF
                faceCtrl.SetSceneMode(ExpressionSceneMode.Normal);
                if (!faceCtrl.StartVirtualClip("normal_1"))
                    errors.Add("Failed to start virtual clip 'normal_1'");

                faceCtrl.StepSimulation(0.5f);
                subHud.StepSubtitleSync(vrActiveOverride: false);
                if (!subHud.IsVisible || subHud.CurrentDisplayedText != "English Normal Line")
                    errors.Add($"PC Subtitle 'normal_1' (EN) expected 'English Normal Line', got visible={subHud.IsVisible} text='{subHud.CurrentDisplayedText}'");

                subHud.StepSubtitleSync(vrActiveOverride: true);
                if (!subHud.IsVisible || !subHud.HasVrOverlayAlwaysOnTop)
                    errors.Add($"VR Subtitle HUD overlay check failed: visible={subHud.IsVisible} overlay={subHud.HasVrOverlayAlwaysOnTop} qT={subHud.VrTmpRenderQueue} hasWin={subHud.HasWindowBackground}");
                if (subHud.HasWindowBackground)
                    errors.Add("VoiceSubtitleHud must be text-only (no background window/border Image)");
                if (subHud.ActiveSortingOrder >= 5000)
                    errors.Add($"VoiceSubtitleHud sortingOrder ({subHud.ActiveSortingOrder}) must be < SettingsMenuUI (5000)");
                if (subHud.VrTmpRenderQueue != VoiceSubtitleHud.VrOverlayTmpRenderQueue ||
                    subHud.VrTmpRenderQueue >= SettingsMenuInputAndPlacement.VrOverlayRenderQueue)
                    errors.Add($"VoiceSubtitleHud VR renderQueue ({subHud.VrTmpRenderQueue}) must sit between 3D objects (<=3002) and Menu/Controller UI (>=4000)");
                if (subHud.PcBoxAnchorMin.y > 0.01f)
                    errors.Add($"PC VoiceSubtitleHud expected bottom-anchored (anchorMin.y=0), got {subHud.PcBoxAnchorMin.y:F2}");
                if (subHud.VrLocalY > -0.28f)
                    errors.Add($"VR VoiceSubtitleHud expected bottom-of-view placement (localY <= -0.28), got {subHud.VrLocalY:F3}");

                // Live language switch mid-clip to 'ja' -> immediately updates to "日本語ノーマル字幕テスト"!
                advCtrl.SelectLanguage("ja");
                subHud.StepSubtitleSync(vrActiveOverride: false);
                if (!subHud.IsVisible || subHud.CurrentDisplayedText != "日本語ノーマル字幕テスト")
                    errors.Add($"Live JA switch mid-clip expected '日本語ノーマル字幕テスト', got '{subHud.CurrentDisplayedText}'");

                // Empty subtitle clip ('continue_1': "") AND BOTH normal/n-series idling clips MUST stay hidden!
                faceCtrl.StartVirtualClip("continue_1");
                faceCtrl.StepSimulation(0.1f);
                subHud.StepSubtitleSync(vrActiveOverride: false);
                if (subHud.IsVisible)
                    errors.Add("Empty subtitle clip 'continue_1' should hide VoiceSubtitleHud");

                faceCtrl.StartVirtualClip("idling_1");
                faceCtrl.StepSimulation(0.1f);
                subHud.StepSubtitleSync(vrActiveOverride: false);
                if (subHud.IsVisible)
                    errors.Add("Normal idling clip 'idling_1' must NOT display subtitles");

                faceCtrl.SetSceneMode(ExpressionSceneMode.NSeries);
                faceCtrl.StartVirtualClip("n_idling_1");
                faceCtrl.StepSimulation(0.1f);
                subHud.StepSubtitleSync(vrActiveOverride: false);
                if (subHud.IsVisible)
                    errors.Add("N-series idling clip 'n_idling_1' must NOT display subtitles");
                faceCtrl.SetSceneMode(ExpressionSceneMode.Normal);

                // Simple string clip ('change_1') + live Tab 3 Subtitles OFF toggle -> event hides HUD automatically!
                faceCtrl.StartVirtualClip("change_1");
                faceCtrl.StepSimulation(0.1f);
                subHud.StepSubtitleSync(vrActiveOverride: false);
                if (!subHud.IsVisible || subHud.CurrentDisplayedText != "日本語チェンジ字幕")
                    errors.Add($"Simple subtitle 'change_1' expected '日本語チェンジ字幕', got '{subHud.CurrentDisplayedText}'");

                advCtrl.SetSubtitlesEnabled(false);
                subHud.StepSubtitleSync(vrActiveOverride: false);
                if (subHud.IsVisible)
                    errors.Add("VoiceSubtitleHud remained visible after advCtrl.SetSubtitlesEnabled(false)");

                faceCtrl.StopVoice();
                advCtrl.SetSubtitlesEnabled(true);

                // 6. Malformed format + invalid JSON fallback checks
                File.WriteAllText(tmpBadFmtPath, "{ \"advanced\": { \"save\": { \"slot_title_format\": \"Broken {9}\" } } }", new UTF8Encoding(false));
                UiLocalizationManager.LoadFromFileForTesting(tmpBadFmtPath);
                if (UiLocalizationManager.Format("advanced.save.slot_title_format", "スロット {0}", 2) != "スロット 2")
                    errors.Add("Malformed format fallback failed");

                File.WriteAllText(tmpInvalidPath, "{ this is not valid json", new UTF8Encoding(false));
                if (UiLocalizationManager.LoadFromFileForTesting(tmpInvalidPath))
                    errors.Add("Malformed JSON unexpectedly reported success");
                if (UiLocalizationManager.Get("menu.tabs.character") != "キャラクター")
                    errors.Add("Malformed JSON failed built-in default fallback");

                // 7. Restore default shipped StreamingAssets/Localization/ja.json
                UiLocalizationManager.SetTestLocalizationDirectoryOverride(null);
                menuCtrl.ApplyLocalizedLabels();
                guideUi.RefreshVisibilityAndText(force: true, vrActiveOverride: true);
                AssertTmpText(menuCtrl.transform, "Tab_0/Label", "シーン・モーション", errors);

                LogVerifyResult(errors, sceneBoundStatic, enMap.Count);
                return errors.Count == 0;
            }
            finally
            {
                UiLocalizationManager.SetTestLocalizationDirectoryOverride(null);
                TryDeleteDirectory(tmpLocDir);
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
                { "scene_motion.scenes.0", "Kneeling" },
                { "scene_motion.scenes.1", "Kneeling B" },
                { "scene_motion.scenes.2", "On Lap" },
                { "scene_motion.scenes.3", "All Fours" },
                { "scene_motion.scenes.4", "Supine" },
                { "scene_motion.motions.0.0", "Kneel Slow" },
                { "scene_motion.motions.2.0", "Lap Slow" },
                { "scene_motion.motions.2.1", "Lap Medium" },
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
                { "character.parts.cap", "Cap" },
                { "character.parts.hairpin", "Hairpin" },
                { "character.hair_color", "Hair Color" },
                { "character.eye_color", "Eye Color" },
                { "advanced.save.header", "Save" },
                { "advanced.save.slot_title_format", "Slot {0}" },
                { "advanced.save.empty", "Empty" },
                { "advanced.quality.header", "Quality" },
                { "advanced.quality.very_high", "Ultra" },
                { "advanced.device.run_start", "Start" },
                { "advanced.device.status_disconnected", "Disconnected" },
                { "advanced.language.header", "Language & Subtitles" },
                { "advanced.language.language_label", "Language" },
                { "advanced.language.subtitle_label", "Subtitles" },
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
            Debug.Log($"UI_L10N_VERIFY_DIAG: ok={ok} boundStatic={boundStatic} defaultKeys={UiLocalizationManager.DefaultKeyCount} subtitleClips={VoiceSubtitleManager.CanonicalVoiceClipIds.Length} enTestedKeys={enTested} errors={errors.Count}");
            Debug.Log($"RESULT_JSON: {{\"ok\":{(ok ? "true" : "false")},\"boundStatic\":{boundStatic},\"defaultKeys\":{UiLocalizationManager.DefaultKeyCount},\"subtitleClips\":{VoiceSubtitleManager.CanonicalVoiceClipIds.Length},\"enTestedKeys\":{enTested},\"errors\":{errors.Count}}}");
        }

        private static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        private static void TryDeleteDirectory(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
        }

        public static void SyncVoiceSubtitleAndVrOverlayMaterialsBatch()
        {
            int syncedMats = SyncVrTmpOverlayMaterialAtlases();
            bool sceneSaved = EnsureVoiceSubtitleHudInPlayableScene();
            Debug.Log($"SUB_VR_SYNC: syncedMats={syncedMats} sceneSaved={sceneSaved}");
            DiagnoseVoiceSubtitleVrBatch();
        }

        private static int SyncVrTmpOverlayMaterialAtlases()
        {
            var pairs = new (string fontPath, string[] matPaths)[]
            {
                ("Assets/UI/Fonts/NotoSansJP-Medium SDF.asset", new[]
                {
                    "Assets/UI/Materials/NotoSansJP-Medium_SDF_VrOverlay.mat",
                    "Assets/UI/Materials/NotoSansJP-Medium_SDF_GuideOverlay.mat"
                }),
                ("Assets/UI/Fonts/NotoSansJP-Bold SDF.asset", new[]
                {
                    "Assets/UI/Materials/NotoSansJP-Bold_SDF_VrOverlay.mat",
                    "Assets/UI/Materials/NotoSansJP-Bold_SDF_GuideOverlay.mat"
                })
            };

            int synced = 0;
            foreach (var pair in pairs)
            {
                var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(pair.fontPath);
                if (font == null || font.atlasTexture == null) continue;
                Texture liveAtlas = font.atlasTexture;
                foreach (string matPath in pair.matPaths)
                {
                    var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                    if (mat == null || !mat.HasProperty("_MainTex")) continue;
                    Texture prevTex = mat.GetTexture("_MainTex");
                    Debug.Log($"SUB_VR_DIAG_ASSETMAT: mat={mat.name} prevTex={(prevTex != null ? prevTex.name : "null")} liveAtlas={liveAtlas.name}");
                    if (prevTex != liveAtlas)
                    {
                        mat.SetTexture("_MainTex", liveAtlas);
                        EditorUtility.SetDirty(mat);
                        synced++;
                    }
                }
            }
            if (synced > 0)
                AssetDatabase.SaveAssets();
            return synced;
        }

        public static void DiagnoseVoiceSubtitleVrBatch()
        {
            var scene = EditorSceneManager.OpenScene(PlayableScenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError("SUB_VR_DIAG: Failed to open PlayableScene");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var subHud = UnityEngine.Object.FindFirstObjectByType<VoiceSubtitleHud>(FindObjectsInactive.Include);
            var climaxHud = UnityEngine.Object.FindFirstObjectByType<ClimaxCountdownHud>(FindObjectsInactive.Include);
            var faceCtrl = UnityEngine.Object.FindFirstObjectByType<CharacterFaceExpressionController>(FindObjectsInactive.Include);
            var advCtrl = UnityEngine.Object.FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
            var vrLoco = UnityEngine.Object.FindFirstObjectByType<VrLocomotionRigController>(FindObjectsInactive.Include);
            var mainCam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>(FindObjectsInactive.Include);

            if (subHud == null || faceCtrl == null || mainCam == null)
            {
                Debug.LogError($"SUB_VR_DIAG: Missing refs subHud={subHud != null} face={faceCtrl != null} cam={mainCam != null}");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var so = new SerializedObject(subHud);
            TMP_FontAsset font = so.FindProperty("subtitleFont")?.objectReferenceValue as TMP_FontAsset;
            Material vrTmpMatProp = so.FindProperty("vrOverlayTmpMaterial")?.objectReferenceValue as Material;
            Debug.Log(
                $"SUB_VR_DIAG_SERIALIZED: vrDist={so.FindProperty("vrDistanceMeters")?.floatValue:F3} " +
                $"vrVert={so.FindProperty("vrVerticalOffsetMeters")?.floatValue:F3} " +
                $"vrPitch={so.FindProperty("vrPitchDegrees")?.floatValue:F2} " +
                $"vrScale={so.FindProperty("vrCanvasScale")?.floatValue:F6} " +
                $"maxW={so.FindProperty("maxBoxWidthPx")?.floatValue:F1} " +
                $"fontSize={so.FindProperty("fontSizePx")?.floatValue:F1} " +
                $"outlineW={so.FindProperty("outlineWidth")?.floatValue:F3} " +
                $"dilate={so.FindProperty("faceDilate")?.floatValue:F3} " +
                $"font={(font != null ? font.name : "null")} " +
                $"vrTmpMat={(vrTmpMatProp != null ? vrTmpMatProp.name : "null")}");

            bool origSubtitlesEnabled = advCtrl != null && advCtrl.SubtitlesEnabled;
            try
            {
            // Simulate VR 1.3x world scale on XR_Origin
            if (vrLoco != null)
                vrLoco.ApplyVrWorldScale(vrActiveOverride: true);

            if (advCtrl != null) advCtrl.SetSubtitlesEnabled(true);
            VoiceSubtitleManager.LoadForLanguage("ja");
            faceCtrl.SetSceneMode(ExpressionSceneMode.Normal);
            faceCtrl.StartVirtualClip("normal_1");
            faceCtrl.StepSimulation(0.25f);
            subHud.StepSubtitleSync(vrActiveOverride: true);

            bool climaxOk = true;
            if (climaxHud != null)
            {
                climaxHud.UpdateCountdown(5f, 10f);
                climaxOk = climaxHud.HasVrOverlayAlwaysOnTop;
                climaxHud.Hide();
            }

            Transform vrCanvasTr = mainCam.transform.Find("VoiceSubtitleHud_VR");
            TMP_Text vrTmp = vrCanvasTr != null ? vrCanvasTr.GetComponentInChildren<TMP_Text>(true) : null;
            if (vrCanvasTr == null || vrTmp == null)
            {
                Debug.LogError($"SUB_VR_DIAG: vrCanvas={vrCanvasTr != null} vrTmp={vrTmp != null}");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            vrTmp.ForceMeshUpdate(ignoreActiveState: true, forceTextReparsing: true);
            vrTmp.Rebuild(UnityEngine.UI.CanvasUpdate.PreRender);
            vrTmp.canvasRenderer.SetMesh(vrTmp.mesh);
            vrTmp.canvasRenderer.SetMaterial(vrTmp.fontSharedMaterial, 0);
            Canvas.ForceUpdateCanvases();

            var cr = vrTmp.canvasRenderer;
            Vector3 vpCenter = mainCam.WorldToViewportPoint(vrTmp.transform.TransformPoint(vrTmp.textBounds.center));
            Vector3 vpMin = mainCam.WorldToViewportPoint(vrTmp.transform.TransformPoint(vrTmp.textBounds.min));
            Vector3 vpMax = mainCam.WorldToViewportPoint(vrTmp.transform.TransformPoint(vrTmp.textBounds.max));
            var m = vrTmp.mesh;
            Vector3 n0 = (m != null && m.normals != null && m.normals.Length > 0) ? m.normals[0] : Vector3.zero;
            Color32 c0 = (m != null && m.colors32 != null && m.colors32.Length > 0) ? m.colors32[0] : default;
            var uvList = new List<Vector4>();
            if (m != null) m.GetUVs(0, uvList);
            Vector4 mUv0 = uvList.Count > 0 ? uvList[0] : Vector4.zero;
            Debug.Log(
                $"SUB_VR_DIAG_CR: camMask=0x{mainCam.cullingMask:X} layer={vrTmp.gameObject.layer} " +
                $"crMatCnt={cr.materialCount} crMat0={(cr.materialCount > 0 && cr.GetMaterial(0) != null ? cr.GetMaterial(0).name : "null")} " +
                $"crAlpha={cr.GetAlpha():F2} crCull={cr.cull} meshVerts={(m != null ? m.vertexCount : -1)} " +
                $"n0={n0} c0=({c0.r},{c0.g},{c0.b},{c0.a}) mUv0={mUv0:F4} " +
                $"vpCenter={vpCenter:F3} vpMin={vpMin:F3} vpMax={vpMax:F3} activeInH={vrTmp.gameObject.activeInHierarchy}");

            Material activeMat = vrTmp.fontSharedMaterial;
            string kwStr = activeMat != null ? string.Join(",", activeMat.shaderKeywords) : "null";
            Texture activeTex = activeMat != null && activeMat.HasProperty("_MainTex") ? activeMat.GetTexture("_MainTex") : null;
            Texture2D activeTex2D = activeTex as Texture2D;
            bool texMatchesLiveAtlas = activeTex != null && vrTmp.font != null && activeTex == vrTmp.font.atlasTexture;

            Debug.Log(
                $"SUB_VR_DIAG_MAT: mat={(activeMat != null ? activeMat.name : "null")} shader={(activeMat != null && activeMat.shader != null ? activeMat.shader.name : "null")} " +
                $"q={(activeMat != null ? activeMat.renderQueue : -1)} kw=[{kwStr}] " +
                $"dilate={(activeMat != null && activeMat.HasProperty("_FaceDilate") ? activeMat.GetFloat("_FaceDilate") : -99f):F3} " +
                $"outlineW={(activeMat != null && activeMat.HasProperty("_OutlineWidth") ? activeMat.GetFloat("_OutlineWidth") : -99f):F3} " +
                $"outlineSoft={(activeMat != null && activeMat.HasProperty("_OutlineSoftness") ? activeMat.GetFloat("_OutlineSoftness") : -99f):F3} " +
                $"tex={(activeTex2D != null ? $"{activeTex2D.name} {activeTex2D.width}x{activeTex2D.height} fmt={activeTex2D.format}" : "null")} " +
                $"texMatchesAtlas={texMatchesLiveAtlas} climaxVrOverlayOk={climaxOk} subHudVrOverlayOk={subHud.HasVrOverlayAlwaysOnTop}");

            // Render ONLY VoiceSubtitleHud_VR from a dedicated non-stereo capture camera at Main Camera's
            // exact VR pose (90deg FOV, 1024x1024 RT) so URP batchmode renders cleanly without stereo eye gating.
            Canvas vrCanvas = vrCanvasTr.GetComponent<Canvas>();
            Camera prevWorldCam = vrCanvas != null ? vrCanvas.worldCamera : null;
            var hiddenRenderers = new List<Renderer>();
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (r != null && r.enabled)
                {
                    hiddenRenderers.Add(r);
                    r.enabled = false;
                }
            }
            var hiddenCanvases = new List<Canvas>();
            foreach (var c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (c != null && c.enabled && c.gameObject != vrCanvasTr.gameObject)
                {
                    hiddenCanvases.Add(c);
                    c.enabled = false;
                }
            }

            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            var diagCamGo = new GameObject("__DiagSubVrCam");
            diagCamGo.transform.position = mainCam.transform.position;
            diagCamGo.transform.rotation = mainCam.transform.rotation;
            var diagCam = diagCamGo.AddComponent<Camera>();
            diagCam.clearFlags = CameraClearFlags.SolidColor;
            diagCam.backgroundColor = new Color(0.5f, 0.5f, 0.5f, 1f);
            diagCam.fieldOfView = 90f;
            diagCam.nearClipPlane = 0.01f;
            diagCam.farClipPlane = 50f;
            diagCam.cullingMask = -1;
            diagCam.allowMSAA = false;
            diagCam.stereoTargetEye = StereoTargetEyeMask.None;
            if (vrCanvas != null) vrCanvas.worldCamera = diagCam;

            var rt = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var tex = new Texture2D(1024, 1024, TextureFormat.RGBA32, false, false);
            bool renderOk = false;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                diagCam.targetTexture = rt;
                Canvas.ForceUpdateCanvases();
                diagCam.Render();

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;

                // Measure Canvas render first; if EditMode Canvas batching didn't emit geometry, also test exact TMP mesh+mat via MeshRenderer!
                AnalyzeSubtitleRender(tex, rt.width, rt.height, out int bw, out int bh, out int minX, out int minY, out int maxX, out int maxY, out int nonBg, out int brightFace, out int darkOutline, out float minLum, out float maxLum, out Color32 bgRef);
                Debug.Log(
                    $"SUB_VR_DIAG_CANVAS_RENDER: bgRef=({bgRef.r},{bgRef.g},{bgRef.b}) lumRange=({minLum:F2}..{maxLum:F2}) " +
                    $"channels={(vrCanvas != null ? vrCanvas.additionalShaderChannels.ToString() : "null")} " +
                    $"bbox=({minX},{minY})-({maxX},{maxY}) sizePx={bw}x{bh} nonBgPx={nonBg} brightFacePx={brightFace} darkOutlinePx={darkOutline}");

                if (nonBg == 0 && vrTmp.mesh != null && vrTmp.fontSharedMaterial != null)
                {
                    var mrGo = new GameObject("__DiagSubMeshProbe");
                    mrGo.transform.position = vrTmp.transform.position;
                    mrGo.transform.rotation = vrTmp.transform.rotation;
                    mrGo.transform.localScale = vrTmp.transform.lossyScale;
                    var mf = mrGo.AddComponent<MeshFilter>();
                    mf.sharedMesh = vrTmp.mesh;
                    var mr = mrGo.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = vrTmp.fontSharedMaterial;
                    try
                    {
                        diagCam.Render();
                        prev = RenderTexture.active;
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                        tex.Apply();
                        RenderTexture.active = prev;
                        AnalyzeSubtitleRender(tex, rt.width, rt.height, out bw, out bh, out minX, out minY, out maxX, out maxY, out nonBg, out brightFace, out darkOutline, out minLum, out maxLum, out bgRef);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(mrGo);
                    }
                }

                float fillFraction = (bw > 0 && bh > 0) ? (float)nonBg / (bw * bh) : 0f;
                float faceRatio = nonBg > 0 ? (float)brightFace / nonBg : 0f;
                float outlineRatio = nonBg > 0 ? (float)darkOutline / nonBg : 0f;
                renderOk = bw >= 200 && bw <= 960 && bh >= 20 && bh <= 140 &&
                           fillFraction > 0.15f && fillFraction < 0.85f &&
                           faceRatio >= 0.20f && outlineRatio >= 0.10f &&
                           minLum < 0.30f && maxLum > 0.90f;
                Debug.Log(
                    $"SUB_VR_DIAG_RENDER: ok={renderOk} rt={rt.width}x{rt.height} bgRef=({bgRef.r},{bgRef.g},{bgRef.b}) lum=({minLum:F2}..{maxLum:F2}) " +
                    $"channels={(vrCanvas != null ? vrCanvas.additionalShaderChannels.ToString() : "null")} " +
                    $"bbox=({minX},{minY})-({maxX},{maxY}) sizePx={bw}x{bh} bboxFill={fillFraction:P1} " +
                    $"nonBgPx={nonBg} brightFacePx={brightFace}({faceRatio:P1}) darkOutlinePx={darkOutline}({outlineRatio:P1})");
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                if (vrCanvas != null) vrCanvas.worldCamera = prevWorldCam;
                diagCam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(diagCamGo);
                foreach (var r in hiddenRenderers) if (r != null) r.enabled = true;
                foreach (var c in hiddenCanvases) if (c != null) c.enabled = true;
                UnityEngine.Object.DestroyImmediate(tex);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                if (vrLoco != null) vrLoco.ApplyVrWorldScale(vrActiveOverride: false);
            }

            // Also verify long 35-char Japanese subtitle wraps cleanly within vrMaxBoxWidthPx (860px -> 2 balanced centered lines)
            faceCtrl.StartVirtualClip("climax_3");
            faceCtrl.StepSimulation(0.25f);
            subHud.StepSubtitleSync(vrActiveOverride: true);
            vrTmp.ForceMeshUpdate(ignoreActiveState: true, forceTextReparsing: true);
            bool longWrapOk = vrTmp.textInfo.lineCount >= 1 && vrTmp.textInfo.lineCount <= 2 &&
                              vrTmp.textBounds.size.x <= 865f;
            Debug.Log($"SUB_VR_DIAG_LONG: clip='climax_3' lines={vrTmp.textInfo.lineCount} chars={vrTmp.textInfo.characterCount} widthPx={vrTmp.textBounds.size.x:F1} heightPx={vrTmp.textBounds.size.y:F1} ok={longWrapOk}");

            bool allOk = texMatchesLiveAtlas && climaxOk && subHud.HasVrOverlayAlwaysOnTop && renderOk && longWrapOk;
            Debug.Log($"RESULT_JSON: {{\"ok\":{(allOk ? "true" : "false")},\"texMatchesAtlas\":{(texMatchesLiveAtlas ? "true" : "false")},\"climaxOk\":{(climaxOk ? "true" : "false")},\"renderOk\":{(renderOk ? "true" : "false")},\"longWrapOk\":{(longWrapOk ? "true" : "false")}}}");
            }
            finally
            {
                if (faceCtrl != null) faceCtrl.StopVoice();
                if (climaxHud != null) climaxHud.Hide();
                if (subHud != null)
                {
                    subHud.HideImmediate();
                    subHud.DestroyRuntimeCanvases();
                }
                if (vrLoco != null) vrLoco.ApplyVrWorldScale(vrActiveOverride: false);
                if (advCtrl != null) advCtrl.SetSubtitlesEnabled(origSubtitlesEnabled);
            }
        }

        private static void AnalyzeSubtitleRender(
            Texture2D tex, int width, int height,
            out int bw, out int bh,
            out int minX, out int minY, out int maxX, out int maxY,
            out int nonBg, out int brightFace, out int darkOutline,
            out float minLum, out float maxLum,
            out Color32 bgRef)
        {
            Color32[] px = tex.GetPixels32();
            bgRef = px[0];
            minX = width; maxX = -1; minY = height; maxY = -1;
            nonBg = 0; brightFace = 0; darkOutline = 0;
            minLum = 1f; maxLum = 0f;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Color32 c = px[y * width + x];
                    int dr = Mathf.Abs(c.r - bgRef.r);
                    int dg = Mathf.Abs(c.g - bgRef.g);
                    int db = Mathf.Abs(c.b - bgRef.b);
                    if (dr > 12 || dg > 12 || db > 12)
                    {
                        nonBg++;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                        float lum = (c.r + c.g + c.b) / (3f * 255f);
                        if (lum < minLum) minLum = lum;
                        if (lum > maxLum) maxLum = lum;
                        if (lum > 0.72f) brightFace++;
                        else if (lum < 0.38f) darkOutline++;
                    }
                }
            }
            bw = maxX >= minX ? (maxX - minX + 1) : 0;
            bh = maxY >= minY ? (maxY - minY + 1) : 0;
        }
    }
}
#endif
