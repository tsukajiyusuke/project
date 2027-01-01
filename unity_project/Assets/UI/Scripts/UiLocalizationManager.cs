using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;

namespace VRGame.UI
{
    /// <summary>
    /// Metadata for a discovered external localization JSON file in Localization/*.json.
    /// </summary>
    public readonly struct LanguageOptionInfo
    {
        public readonly string Code;
        public readonly string DisplayName;
        public readonly string FilePath;
        public readonly bool IsUserOverride;

        public LanguageOptionInfo(string code, string displayName, string filePath, bool isUserOverride)
        {
            Code = code ?? string.Empty;
            DisplayName = string.IsNullOrEmpty(displayName) ? (code ?? string.Empty) : displayName;
            FilePath = filePath ?? string.Empty;
            IsUserOverride = isUserOverride;
        }
    }

    /// <summary>
    /// External JSON UI localization loader for Menu UI (Tabs 0..3 + Quit + Footer) and VR Controller Guide UI.
    ///
    /// Folder & platform loading rules:
    ///   - Non-Quest (Windows PC Standalone / Editor):
    ///       Reads ONLY from the default shipped folder: &lt;Application.streamingAssetsPath&gt;/Localization/*.json
    ///   - Quest (Android Player):
    ///       Auto-extracts shipped defaults on first launch into &lt;Application.persistentDataPath&gt;/Localization/,
    ///       then scans both StreamingAssets and persistentDataPath (persistentDataPath overrides matching languageCode).
    ///
    /// Any *.json file dropped into Localization/ is automatically discovered and listed in the Tab 3 Language dropdown.
    /// Separate voice subtitle files live under Localization/subtitles/&lt;languageCode&gt;.json (managed by VoiceSubtitleManager).
    /// </summary>
    public static class UiLocalizationManager
    {
        public const string LocalizationFolderName = "Localization";
        public const string SubtitlesFolderName = "subtitles";
        public const string DefaultLanguageCode = "ja";
        public const string DefaultLanguageName = "日本語";
        public const string DefaultJsonFileName = "ja.json";
        public const string ReadmeFileName = "README_LOCALIZATION.txt";

        private static readonly Dictionary<string, string> BuiltinDefaults = BuildDefaultTable();
        private static readonly Dictionary<string, string> ActiveOverrides = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly List<LanguageOptionInfo> DiscoveredLanguages = new List<LanguageOptionInfo>(8);

        private struct OriginalTextStyle
        {
            public float fontSize;
            public bool autoSize;
            public float fontSizeMin;
            public float fontSizeMax;
        }

        private static readonly Dictionary<int, OriginalTextStyle> OriginalStyles = new Dictionary<int, OriginalTextStyle>(128);
        private static readonly List<TMP_FontAsset> RuntimeFallbackFonts = new List<TMP_FontAsset>(8);
        private static readonly List<Font> RuntimeSourceFonts = new List<Font>(8);
        private static TMP_FontAsset _activeCustomTmpFont;
        private static Font _activeCustomSourceFont;
        private static string _activeCustomFontFullPath = string.Empty;

        private static bool _loaded;
        private static bool _hasNonDefaultOverrides;
        private static bool _runtimeFallbacksInitialized;
        private static string _activeSourcePath = string.Empty;
        private static string _activeLanguageName = DefaultLanguageName;
        private static string _activeLanguageCode = DefaultLanguageCode;
        private static string _activeCustomFontFile = string.Empty;
        private static string _lastLoadError = string.Empty;
        private static string _testDirectoryOverride = string.Empty;

        public static event Action OnLocalizationReloaded;

        public static bool IsLoaded => _loaded;
        public static bool HasNonDefaultOverrides => _hasNonDefaultOverrides;
        public static string ActiveSourcePath => _activeSourcePath;
        public static string ActiveLanguageName => _activeLanguageName;
        public static string ActiveLanguageCode => _activeLanguageCode;
        public static string LastLoadError => _lastLoadError;
        public static int DefaultKeyCount => BuiltinDefaults.Count;
        public static int ActiveOverrideCount => ActiveOverrides.Count;
        public static IReadOnlyList<LanguageOptionInfo> AvailableLanguages
        {
            get
            {
                EnsureLoaded();
                return DiscoveredLanguages;
            }
        }

        public static IReadOnlyDictionary<string, string> GetBuiltinDefaults() => BuiltinDefaults;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnSubsystemRegistration()
        {
            CleanupRuntimeFontFallbacks();
            _loaded = false;
            _hasNonDefaultOverrides = false;
            _testDirectoryOverride = string.Empty;
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void RegisterEditorPlayModeFontCleanup()
        {
            UnityEditor.EditorApplication.playModeStateChanged -= HandleEditorPlayModeStateChanged;
            UnityEditor.EditorApplication.playModeStateChanged += HandleEditorPlayModeStateChanged;
        }

        private static void HandleEditorPlayModeStateChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
                CleanupRuntimeFontFallbacks();
        }
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InitializeOnGameStartup()
        {
            string startupLang = DefaultLanguageCode;
            if (AdvancedSettingsController.TryReadPersistedLanguageCode(out string persistedLang))
                startupLang = persistedLang;
            Reload(startupLang);
        }

        public static void EnsureLoaded()
        {
            if (!_loaded)
                Reload(DefaultLanguageCode);
        }

        /// <summary>
        /// Scans available Localization/*.json files and loads the requested language code (falling back to 'ja' if unavailable).
        /// </summary>
        public static void Reload(string preferredLanguageCode = null)
        {
            _loaded = true;
            _lastLoadError = string.Empty;
            string requestedCode = string.IsNullOrEmpty(preferredLanguageCode)
                ? (string.IsNullOrEmpty(_activeLanguageCode) ? DefaultLanguageCode : _activeLanguageCode)
                : preferredLanguageCode.Trim();

            if (Application.isPlaying)
                EnsureQuestUserTemplatesExtracted();

            DiscoverAvailableLanguages();

            if (!TryLoadDiscoveredLanguageInternal(requestedCode))
            {
                if (!string.Equals(requestedCode, DefaultLanguageCode, StringComparison.OrdinalIgnoreCase))
                {
                    Debug.LogWarning($"UI_L10N_WARN: Requested language '{requestedCode}' not found; falling back to '{DefaultLanguageCode}'.");
                    TryLoadDiscoveredLanguageInternal(DefaultLanguageCode);
                }
            }

            VoiceSubtitleManager.LoadForLanguage(_activeLanguageCode, _testDirectoryOverride);

            Debug.Log(
                $"UI_L10N_LOADED: lang='{_activeLanguageName}'({_activeLanguageCode}) available={DiscoveredLanguages.Count} " +
                $"overrides={ActiveOverrides.Count}/{BuiltinDefaults.Count} nonDefault={_hasNonDefaultOverrides} source='{_activeSourcePath}' error='{_lastLoadError}'");

            NotifyReloaded();
        }

        /// <summary>
        /// Switches active UI + Voice Subtitle language immediately without restarting the game.
        /// </summary>
        public static bool SelectLanguage(string languageCode)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(languageCode))
                languageCode = DefaultLanguageCode;

            DiscoverAvailableLanguages();
            bool found = TryLoadDiscoveredLanguageInternal(languageCode);
            if (!found && !string.Equals(languageCode, DefaultLanguageCode, StringComparison.OrdinalIgnoreCase))
                TryLoadDiscoveredLanguageInternal(DefaultLanguageCode);

            VoiceSubtitleManager.LoadForLanguage(_activeLanguageCode, _testDirectoryOverride);
            NotifyReloaded();
            return found;
        }

        /// <summary>
        /// Temporarily redirects localization folder scanning for isolated automated verification (pass null/empty to restore default).
        /// </summary>
        public static void SetTestLocalizationDirectoryOverride(string customLocalizationDir)
        {
            _testDirectoryOverride = customLocalizationDir ?? string.Empty;
            Reload(DefaultLanguageCode);
        }

        /// <summary>
        /// Loads an explicit external JSON file directly (for automated verification). Missing keys fall back to defaults.
        /// </summary>
        public static bool LoadFromFileForTesting(string filePath)
        {
            _loaded = true;
            _lastLoadError = string.Empty;
            ActiveOverrides.Clear();
            _activeSourcePath = string.Empty;
            _activeLanguageName = DefaultLanguageName;
            _activeLanguageCode = DefaultLanguageCode;
            _activeCustomFontFile = string.Empty;

            bool ok = false;
            if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
            {
                string raw = TryReadUtf8File(filePath);
                if (!string.IsNullOrEmpty(raw))
                {
                    ok = TryMergeJsonString(raw, filePath);
                    if (ok)
                        _activeSourcePath = filePath;
                }
            }
            else
            {
                _lastLoadError = $"File not found: '{filePath}'";
                Debug.LogWarning($"UI_L10N_WARN: {_lastLoadError}");
            }

            RecomputeNonDefaultFlag();
            if (Application.isPlaying)
                EnsureRuntimeFontFallbacks(_activeSourcePath, _activeCustomFontFile);

            VoiceSubtitleManager.LoadForLanguage(_activeLanguageCode, _testDirectoryOverride);
            NotifyReloaded();
            return ok;
        }

        /// <summary>
        /// Checks whether the currently loaded external localization JSON explicitly defines a key.
        /// </summary>
        public static bool TryGetActiveOverride(string key, out string value)
        {
            EnsureLoaded();
            if (!string.IsNullOrEmpty(key) && ActiveOverrides.TryGetValue(key, out string ov))
            {
                value = ov;
                return true;
            }
            value = null;
            return false;
        }

        /// <summary>
        /// Resolves a localized string by key with guaranteed fallback (never returns null).
        /// </summary>
        public static string Get(string key, string fallback = null)
        {
            EnsureLoaded();
            if (!string.IsNullOrEmpty(key))
            {
                if (ActiveOverrides.TryGetValue(key, out string ov) && !string.IsNullOrEmpty(ov))
                    return ov;
                if (BuiltinDefaults.TryGetValue(key, out string defVal) && !string.IsNullOrEmpty(defVal))
                    return defVal;
            }
            return fallback ?? string.Empty;
        }

        /// <summary>
        /// Formats a localized template string safely; invalid translator placeholders fall back cleanly without throwing.
        /// </summary>
        public static string Format(string key, string fallbackFormat, params object[] args)
        {
            string fmt = Get(key, fallbackFormat);
            if (args == null || args.Length == 0)
                return fmt;

            try
            {
                return string.Format(CultureInfo.InvariantCulture, fmt, args);
            }
            catch (FormatException ex)
            {
                Debug.LogWarning($"UI_L10N_FORMAT_WARN: Invalid format string for key '{key}' ('{fmt}'): {ex.Message}. Falling back to default.");
                string defFmt = BuiltinDefaults.TryGetValue(key, out string d) ? d : (fallbackFormat ?? string.Empty);
                try
                {
                    return string.Format(CultureInfo.InvariantCulture, defFmt, args);
                }
                catch
                {
                    return defFmt;
                }
            }
        }

        /// <summary>
        /// Applies localized text to a TMP_Text component.
        /// Keeps default Japanese 100% pixel-identical; when non-default translated text is active, enables smooth
        /// auto-sizing within [56%..100%] of the original font size so longer translations never overflow buttons.
        /// </summary>
        public static void ApplyText(TMP_Text tmp, string text, bool allowAutoFit = true)
        {
            if (tmp == null) return;
            int id = tmp.GetInstanceID();
            if (!OriginalStyles.TryGetValue(id, out OriginalTextStyle orig))
            {
                orig = new OriginalTextStyle
                {
                    fontSize = tmp.fontSize,
                    autoSize = tmp.enableAutoSizing,
                    fontSizeMin = tmp.fontSizeMin,
                    fontSizeMax = tmp.fontSizeMax
                };
                OriginalStyles[id] = orig;
            }

            if (allowAutoFit && _hasNonDefaultOverrides)
            {
                if (!orig.autoSize)
                {
                    tmp.enableAutoSizing = true;
                    tmp.fontSizeMax = orig.fontSize;
                    tmp.fontSizeMin = Mathf.Max(9f, Mathf.Round(orig.fontSize * 0.56f));
                }
            }
            else if (allowAutoFit)
            {
                tmp.enableAutoSizing = orig.autoSize;
                tmp.fontSize = orig.fontSize;
                tmp.fontSizeMin = orig.fontSizeMin;
                tmp.fontSizeMax = orig.fontSizeMax;
            }

            tmp.text = text ?? string.Empty;
        }

        public static void ApplyKey(TMP_Text tmp, string key, string fallback = null, bool allowAutoFit = true)
        {
            ApplyText(tmp, Get(key, fallback), allowAutoFit);
        }

        public static string GetStreamingLocalizationDir()
        {
            return Path.Combine(Application.streamingAssetsPath, LocalizationFolderName);
        }

        public static string GetQuestPersistentLocalizationDir()
        {
            return Path.Combine(Application.persistentDataPath, LocalizationFolderName);
        }

        public static bool IsQuestExternalOverrideEnabled()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return true;
#else
            return false;
#endif
        }

        public static string GetStreamingJsonPath(string fileName = DefaultJsonFileName)
        {
            return Path.Combine(GetStreamingLocalizationDir(), fileName);
        }

        internal static string TryReadTextFileOrStreamingAsset(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (path.Contains("://") || path.Contains(":///"))
            {
                try
                {
                    using (var req = UnityWebRequest.Get(path))
                    {
                        var op = req.SendWebRequest();
                        int guard = 0;
                        while (!op.isDone && guard++ < 500000) { }
                        if (req.result == UnityWebRequest.Result.Success)
                            return req.downloadHandler.text;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"UI_L10N_WARN: Failed reading StreamingAsset '{path}': {ex.Message}");
                }
                return null;
            }

            return File.Exists(path) ? TryReadUtf8File(path) : null;
        }

        internal static string TryReadUtf8File(string path)
        {
            try
            {
                return File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                _lastLoadError = $"Failed to read '{path}': {ex.Message}";
                Debug.LogWarning($"UI_L10N_WARN: {_lastLoadError}");
                return null;
            }
        }

        private static void DiscoverAvailableLanguages()
        {
            DiscoveredLanguages.Clear();
            var byCode = new Dictionary<string, LanguageOptionInfo>(StringComparer.OrdinalIgnoreCase);

            // Always seed built-in Japanese entry first (may be enriched with file path below)
            byCode[DefaultLanguageCode] = new LanguageOptionInfo(DefaultLanguageCode, DefaultLanguageName, string.Empty, isUserOverride: false);

            if (!string.IsNullOrEmpty(_testDirectoryOverride))
            {
                ScanDirectoryForLanguageFiles(_testDirectoryOverride, isUserOverride: true, byCode);
            }
            else
            {
                // Base layer: default shipped StreamingAssets/Localization/*.json (ONLY source on non-Quest platforms!)
                string streamingDir = GetStreamingLocalizationDir();
                if (!streamingDir.Contains("://") && Directory.Exists(streamingDir))
                {
                    ScanDirectoryForLanguageFiles(streamingDir, isUserOverride: false, byCode);
                }
                else
                {
                    // On Android/Quest APK StreamingAssets cannot be enumerated via Directory.GetFiles,
                    // so probe shipped ja.json explicitly before scanning Quest persistentDataPath.
                    string shippedJa = GetStreamingJsonPath(DefaultJsonFileName);
                    string rawJa = TryReadTextFileOrStreamingAsset(shippedJa);
                    if (!string.IsNullOrEmpty(rawJa))
                    {
                        TryExtractMeta(rawJa, DefaultLanguageCode, out string code, out string displayName);
                        byCode[code] = new LanguageOptionInfo(code, displayName, shippedJa, isUserOverride: false);
                    }
                }

                // Quest-only external user folder (Android/data/<pkg>/files/Localization/*.json)
                if (IsQuestExternalOverrideEnabled())
                {
                    string questDir = GetQuestPersistentLocalizationDir();
                    if (Directory.Exists(questDir))
                        ScanDirectoryForLanguageFiles(questDir, isUserOverride: true, byCode);
                }
            }

            // Keep default 'ja' first, then sort all additional languages alphabetically by display name / code
            if (byCode.TryGetValue(DefaultLanguageCode, out var jaInfo))
                DiscoveredLanguages.Add(jaInfo);

            var extras = new List<LanguageOptionInfo>(byCode.Count);
            foreach (var kv in byCode)
            {
                if (!string.Equals(kv.Key, DefaultLanguageCode, StringComparison.OrdinalIgnoreCase))
                    extras.Add(kv.Value);
            }
            extras.Sort((a, b) => string.Compare(a.Code, b.Code, StringComparison.OrdinalIgnoreCase));
            DiscoveredLanguages.AddRange(extras);
        }

        private static void ScanDirectoryForLanguageFiles(
            string dirPath,
            bool isUserOverride,
            Dictionary<string, LanguageOptionInfo> byCode)
        {
            if (string.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath))
                return;

            string[] files;
            try
            {
                files = Directory.GetFiles(dirPath, "*.json", SearchOption.TopDirectoryOnly);
            }
            catch
            {
                return;
            }

            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                string filePath = files[i];
                string baseName = Path.GetFileNameWithoutExtension(filePath);
                if (string.IsNullOrEmpty(baseName))
                    continue;

                string raw = TryReadUtf8File(filePath);
                if (string.IsNullOrEmpty(raw))
                    continue;

                if (!TryExtractMeta(raw, baseName, out string code, out string displayName))
                    continue;

                byCode[code] = new LanguageOptionInfo(code, displayName, filePath, isUserOverride);
            }
        }

        private static bool TryExtractMeta(string rawJson, string fallbackCode, out string code, out string displayName)
        {
            code = fallbackCode;
            displayName = string.Equals(fallbackCode, DefaultLanguageCode, StringComparison.OrdinalIgnoreCase)
                ? DefaultLanguageName
                : fallbackCode;

            try
            {
                var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
                var parser = new FlatJsonParser(rawJson);
                parser.ParseRootObject(parsed);

                if (parsed.TryGetValue("meta.languageCode", out string c) && !string.IsNullOrWhiteSpace(c))
                    code = c.Trim();
                if (parsed.TryGetValue("meta.languageName", out string n) && !string.IsNullOrWhiteSpace(n))
                    displayName = n.Trim();
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"UI_L10N_WARN: Skipping malformed localization file ({fallbackCode}): {ex.Message}");
                return false;
            }
        }

        private static bool TryLoadDiscoveredLanguageInternal(string languageCode)
        {
            LanguageOptionInfo target = default;
            bool found = false;
            for (int i = 0; i < DiscoveredLanguages.Count; i++)
            {
                if (string.Equals(DiscoveredLanguages[i].Code, languageCode, StringComparison.OrdinalIgnoreCase))
                {
                    target = DiscoveredLanguages[i];
                    found = true;
                    break;
                }
            }

            if (!found)
                return false;

            ActiveOverrides.Clear();
            _lastLoadError = string.Empty;
            _activeSourcePath = target.FilePath;
            _activeLanguageCode = target.Code;
            _activeLanguageName = target.DisplayName;
            _activeCustomFontFile = string.Empty;

            if (!string.IsNullOrEmpty(target.FilePath))
            {
                string raw = TryReadTextFileOrStreamingAsset(target.FilePath);
                if (!string.IsNullOrEmpty(raw))
                    TryMergeJsonString(raw, target.FilePath);
            }

            RecomputeNonDefaultFlag();
            if (Application.isPlaying)
                EnsureRuntimeFontFallbacks(_activeSourcePath, _activeCustomFontFile);

            return true;
        }

        private static void NotifyReloaded()
        {
            try
            {
                OnLocalizationReloaded?.Invoke();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        private static void RecomputeNonDefaultFlag()
        {
            _hasNonDefaultOverrides = false;
            foreach (var kv in ActiveOverrides)
            {
                if (kv.Key.StartsWith("meta.", StringComparison.Ordinal))
                    continue;
                if (!BuiltinDefaults.TryGetValue(kv.Key, out string defVal) ||
                    !string.Equals(kv.Value, defVal, StringComparison.Ordinal))
                {
                    _hasNonDefaultOverrides = true;
                    break;
                }
            }
        }

        private static void EnsureQuestUserTemplatesExtracted()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                string targetDir = GetQuestPersistentLocalizationDir();
                string targetSubDir = Path.Combine(targetDir, SubtitlesFolderName);
                Directory.CreateDirectory(targetDir);
                Directory.CreateDirectory(targetSubDir);

                string targetJa = Path.Combine(targetDir, DefaultJsonFileName);
                if (!File.Exists(targetJa))
                {
                    string srcJa = TryReadTextFileOrStreamingAsset(GetStreamingJsonPath(DefaultJsonFileName));
                    if (!string.IsNullOrEmpty(srcJa))
                        File.WriteAllText(targetJa, srcJa, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                }

                string targetSubJa = Path.Combine(targetSubDir, DefaultJsonFileName);
                if (!File.Exists(targetSubJa))
                {
                    string srcSubJa = TryReadTextFileOrStreamingAsset(Path.Combine(GetStreamingLocalizationDir(), SubtitlesFolderName, DefaultJsonFileName));
                    if (!string.IsNullOrEmpty(srcSubJa))
                        File.WriteAllText(targetSubJa, srcSubJa, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                }

                string targetReadme = Path.Combine(targetDir, ReadmeFileName);
                if (!File.Exists(targetReadme))
                {
                    string srcReadme = TryReadTextFileOrStreamingAsset(Path.Combine(GetStreamingLocalizationDir(), ReadmeFileName));
                    if (!string.IsNullOrEmpty(srcReadme))
                        File.WriteAllText(targetReadme, srcReadme, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"UI_L10N_WARN: Could not extract Quest localization templates: {ex.Message}");
            }
#endif
        }

        private static bool TryMergeJsonString(string rawJson, string sourceLabel)
        {
            try
            {
                var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
                var parser = new FlatJsonParser(rawJson);
                parser.ParseRootObject(parsed);

                foreach (var kv in parsed)
                {
                    if (string.Equals(kv.Key, "meta.languageName", StringComparison.Ordinal))
                        _activeLanguageName = kv.Value;
                    else if (string.Equals(kv.Key, "meta.languageCode", StringComparison.Ordinal))
                        _activeLanguageCode = kv.Value;
                    else if (string.Equals(kv.Key, "meta.fontFile", StringComparison.Ordinal))
                        _activeCustomFontFile = kv.Value;
                    else if (!kv.Key.StartsWith("meta.", StringComparison.Ordinal) && !string.IsNullOrEmpty(kv.Value))
                        ActiveOverrides[kv.Key] = kv.Value;
                }
                return true;
            }
            catch (Exception ex)
            {
                _lastLoadError = $"Invalid JSON in '{sourceLabel}': {ex.Message}";
                Debug.LogError($"UI_L10N_ERROR: {_lastLoadError}");
                return false;
            }
        }

        private static void EnsureRuntimeFontFallbacks(string sourceJsonPath, string customFontFile)
        {
            if (!Application.isPlaying) return;

            if (!string.IsNullOrEmpty(customFontFile) && !string.IsNullOrEmpty(sourceJsonPath))
            {
                try
                {
                    string baseDir = Path.GetDirectoryName(sourceJsonPath);
                    string fontPath = Path.IsPathRooted(customFontFile)
                        ? customFontFile
                        : (!string.IsNullOrEmpty(baseDir) ? Path.Combine(baseDir, customFontFile) : customFontFile);
                    string fullFontPath = Path.GetFullPath(fontPath);

                    if (File.Exists(fullFontPath))
                    {
                        if (_activeCustomTmpFont != null &&
                            string.Equals(_activeCustomFontFullPath, fullFontPath, StringComparison.OrdinalIgnoreCase))
                        {
                            // Reuse cached dynamic custom font without leaking a fresh atlas
                            RegisterGlobalTmpFallback(_activeCustomTmpFont, _activeCustomSourceFont, prepend: true);
                        }
                        else
                        {
                            RemoveAndDestroyActiveCustomFont();
                            var customFont = new Font(fullFontPath);
                            var customTmp = TMP_FontAsset.CreateFontAsset(customFont);
                            if (customTmp != null)
                            {
                                customTmp.name = "RuntimeLocalizationCustomFont";
                                MarkTmpFontDontSave(customTmp, customFont);
                                _activeCustomTmpFont = customTmp;
                                _activeCustomSourceFont = customFont;
                                _activeCustomFontFullPath = fullFontPath;
                                RegisterGlobalTmpFallback(customTmp, customFont, prepend: true);
                            }
                            else
                            {
                                DestroyUnityObjectSafe(customFont);
                            }
                        }
                    }
                    else
                    {
                        RemoveAndDestroyActiveCustomFont();
                        Debug.LogWarning($"UI_L10N_WARN: Specified meta.fontFile not found: '{fontPath}'");
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"UI_L10N_WARN: Could not load custom font '{customFontFile}': {ex.Message}");
                }
            }
            else if (_activeCustomTmpFont != null)
            {
                RemoveAndDestroyActiveCustomFont();
            }

            if (_runtimeFallbacksInitialized) return;
            _runtimeFallbacksInitialized = true;

            try
            {
                string[] preferredOsFonts =
                {
                    "Segoe UI",
                    "Yu Gothic UI",
                    "Meiryo",
                    "Microsoft YaHei UI",
                    "Malgun Gothic",
                    "Noto Sans",
                    "Roboto",
                    "Arial"
                };

                string[] installed = Font.GetOSInstalledFontNames();
                if (installed == null || installed.Length == 0) return;

                var installedSet = new HashSet<string>(installed, StringComparer.OrdinalIgnoreCase);
                var chosen = new List<string>(6);
                for (int i = 0; i < preferredOsFonts.Length; i++)
                {
                    if (installedSet.Contains(preferredOsFonts[i]))
                        chosen.Add(preferredOsFonts[i]);
                }
                if (chosen.Count == 0) return;

                Font osFont = Font.CreateDynamicFontFromOSFont(chosen.ToArray(), 32);
                if (osFont == null) return;
                TMP_FontAsset osTmp = TMP_FontAsset.CreateFontAsset(osFont);
                if (osTmp == null)
                {
                    DestroyUnityObjectSafe(osFont);
                    return;
                }
                osTmp.name = "RuntimeOSFallbackFont";
                MarkTmpFontDontSave(osTmp, osFont);
                RegisterGlobalTmpFallback(osTmp, osFont, prepend: false);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"UI_L10N_WARN: Optional OS fallback font setup skipped: {ex.Message}");
            }
        }

        private static void MarkTmpFontDontSave(TMP_FontAsset tmpFont, Font srcFont)
        {
            if (srcFont != null)
                srcFont.hideFlags = HideFlags.DontSave;
            if (tmpFont == null)
                return;

            tmpFont.hideFlags = HideFlags.DontSave;
            if (tmpFont.material != null)
                tmpFont.material.hideFlags = HideFlags.DontSave;
            if (tmpFont.atlasTexture != null)
                tmpFont.atlasTexture.hideFlags = HideFlags.DontSave;
            if (tmpFont.atlasTextures != null)
            {
                for (int i = 0; i < tmpFont.atlasTextures.Length; i++)
                {
                    if (tmpFont.atlasTextures[i] != null)
                        tmpFont.atlasTextures[i].hideFlags = HideFlags.DontSave;
                }
            }
        }

        private static void RegisterGlobalTmpFallback(TMP_FontAsset fallback, Font srcFont, bool prepend)
        {
            if (fallback == null) return;
            if (!RuntimeFallbackFonts.Contains(fallback))
                RuntimeFallbackFonts.Add(fallback);
            if (srcFont != null && !RuntimeSourceFonts.Contains(srcFont))
                RuntimeSourceFonts.Add(srcFont);

            var globalFallbacks = TMP_Settings.fallbackFontAssets;
            if (globalFallbacks != null && !globalFallbacks.Contains(fallback))
            {
                if (prepend) globalFallbacks.Insert(0, fallback);
                else globalFallbacks.Add(fallback);
            }
        }

        private static void RemoveAndDestroyActiveCustomFont()
        {
            if (_activeCustomTmpFont != null)
            {
                RuntimeFallbackFonts.Remove(_activeCustomTmpFont);
                RemoveFromGlobalFallbacksAndDestroy(_activeCustomTmpFont);
                _activeCustomTmpFont = null;
            }
            if (_activeCustomSourceFont != null)
            {
                RuntimeSourceFonts.Remove(_activeCustomSourceFont);
                DestroyUnityObjectSafe(_activeCustomSourceFont);
                _activeCustomSourceFont = null;
            }
            _activeCustomFontFullPath = string.Empty;
        }

        public static void CleanupRuntimeFontFallbacks()
        {
            for (int i = 0; i < RuntimeFallbackFonts.Count; i++)
                RemoveFromGlobalFallbacksAndDestroy(RuntimeFallbackFonts[i]);
            RuntimeFallbackFonts.Clear();

            for (int i = 0; i < RuntimeSourceFonts.Count; i++)
                DestroyUnityObjectSafe(RuntimeSourceFonts[i]);
            RuntimeSourceFonts.Clear();

            _activeCustomTmpFont = null;
            _activeCustomSourceFont = null;
            _activeCustomFontFullPath = string.Empty;
            _runtimeFallbacksInitialized = false;
            OriginalStyles.Clear();
        }

        private static void RemoveFromGlobalFallbacksAndDestroy(TMP_FontAsset tmpFont)
        {
            if (tmpFont == null)
                return;

            var globalFallbacks = TMP_Settings.fallbackFontAssets;
            if (globalFallbacks != null)
            {
                for (int i = globalFallbacks.Count - 1; i >= 0; i--)
                {
                    if (globalFallbacks[i] == tmpFont || globalFallbacks[i] == null)
                        globalFallbacks.RemoveAt(i);
                }
            }

            if (tmpFont.material != null)
                DestroyUnityObjectSafe(tmpFont.material);
            if (tmpFont.atlasTextures != null)
            {
                for (int i = 0; i < tmpFont.atlasTextures.Length; i++)
                {
                    if (tmpFont.atlasTextures[i] != null)
                        DestroyUnityObjectSafe(tmpFont.atlasTextures[i]);
                }
            }
            DestroyUnityObjectSafe(tmpFont);
        }

        private static void DestroyUnityObjectSafe(UnityEngine.Object obj)
        {
            if (obj == null)
                return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        /// <summary>
        /// Zero-dependency RFC 8259 JSON parser supporting nested objects (flattened to dot-keys),
        /// flat dot-keys, UTF-8 BOM, full \uXXXX escapes, and optional // line comments.
        /// </summary>
        internal struct FlatJsonParser
        {
            private readonly string _src;
            private int _pos;

            public FlatJsonParser(string src)
            {
                _src = src ?? string.Empty;
                _pos = (_src.Length > 0 && _src[0] == '\uFEFF') ? 1 : 0;
            }

            public void ParseRootObject(Dictionary<string, string> output)
            {
                SkipWsAndComments();
                Expect('{');
                ParseObjectBody(prefix: string.Empty, output: output);
                SkipWsAndComments();
                if (_pos < _src.Length)
                    throw new FormatException($"Unexpected trailing character '{_src[_pos]}' at index {_pos}.");
            }

            private void ParseObjectBody(string prefix, Dictionary<string, string> output)
            {
                SkipWsAndComments();
                if (Peek() == '}') { _pos++; return; }

                while (true)
                {
                    SkipWsAndComments();
                    string key = ParseString();
                    SkipWsAndComments();
                    Expect(':');
                    SkipWsAndComments();

                    string fullKey = string.IsNullOrEmpty(prefix) ? key : (prefix + "." + key);
                    char c = Peek();
                    if (c == '{')
                    {
                        _pos++;
                        ParseObjectBody(fullKey, output);
                    }
                    else if (c == '"')
                    {
                        output[fullKey] = ParseString();
                    }
                    else
                    {
                        SkipUnsupportedValue();
                    }

                    SkipWsAndComments();
                    char sep = Peek();
                    if (sep == ',')
                    {
                        _pos++;
                        SkipWsAndComments();
                        if (Peek() == '}') { _pos++; return; }
                        continue;
                    }
                    if (sep == '}')
                    {
                        _pos++;
                        return;
                    }
                    throw new FormatException($"Expected ',' or '}}' at index {_pos}.");
                }
            }

            private string ParseString()
            {
                Expect('"');
                var sb = new StringBuilder(32);
                while (_pos < _src.Length)
                {
                    char c = _src[_pos++];
                    if (c == '"') return sb.ToString();
                    if (c == '\\')
                    {
                        if (_pos >= _src.Length)
                            throw new FormatException("Unterminated escape sequence.");
                        char esc = _src[_pos++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (_pos + 4 > _src.Length)
                                    throw new FormatException($"Invalid \\u escape at index {_pos}.");
                                string hex = _src.Substring(_pos, 4);
                                _pos += 4;
                                sb.Append((char)Convert.ToInt32(hex, 16));
                                break;
                            default:
                                throw new FormatException($"Unknown escape '\\{esc}' at index {_pos - 1}.");
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                throw new FormatException("Unterminated JSON string.");
            }

            private void SkipUnsupportedValue()
            {
                char c = Peek();
                if (c == '[')
                {
                    _pos++;
                    int depth = 1;
                    while (_pos < _src.Length && depth > 0)
                    {
                        char ch = _src[_pos++];
                        if (ch == '"') { _pos--; ParseString(); }
                        else if (ch == '[') depth++;
                        else if (ch == ']') depth--;
                    }
                    return;
                }
                while (_pos < _src.Length)
                {
                    char ch = _src[_pos];
                    if (ch == ',' || ch == '}' || ch == ']' || char.IsWhiteSpace(ch)) break;
                    _pos++;
                }
            }

            private void SkipWsAndComments()
            {
                while (_pos < _src.Length)
                {
                    char c = _src[_pos];
                    if (char.IsWhiteSpace(c)) { _pos++; continue; }
                    if (c == '/' && _pos + 1 < _src.Length && _src[_pos + 1] == '/')
                    {
                        _pos += 2;
                        while (_pos < _src.Length && _src[_pos] != '\n') _pos++;
                        continue;
                    }
                    break;
                }
            }

            private char Peek()
            {
                if (_pos >= _src.Length)
                    throw new FormatException("Unexpected end of JSON input.");
                return _src[_pos];
            }

            private void Expect(char expected)
            {
                if (_pos >= _src.Length || _src[_pos] != expected)
                    throw new FormatException($"Expected '{expected}' at index {_pos}.");
                _pos++;
            }
        }

        private static Dictionary<string, string> BuildDefaultTable()
        {
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                // === Main Menu Tabs & Shell ===
                { "menu.tabs.scene_motion", "シーン・モーション" },
                { "menu.tabs.auto_transition", "自動遷移" },
                { "menu.tabs.character", "キャラクター" },
                { "menu.tabs.advanced", "詳細設定" },
                { "menu.footer.vr_badge", "L" },
                { "menu.footer.vr_hint", "左スティック押し込みで閉じる" },
                { "menu.footer.pc_badge", "Tab" },
                { "menu.footer.pc_hint", "Tab / Esc で閉じる" },
                { "menu.quit.button", "ゲーム終了" },
                { "menu.quit.modal_title", "ゲーム終了の確認" },
                { "menu.quit.modal_prompt", "ゲームを終了しますか？" },
                { "menu.quit.cancel", "キャンセル" },
                { "menu.quit.confirm", "終了する" },

                // === Tab 0: Scene & Motion ===
                { "scene_motion.scene_header", "シーン選択" },
                { "scene_motion.motion_header", "モーション選択" },
                { "scene_motion.speed_header", "再生速度" },
                { "scene_motion.reset", "リセット" },
                { "scene_motion.bpm_unit", "BPM" },
                { "scene_motion.scene_fallback_format", "シーン {0}" },
                { "scene_motion.motion_format", "モーション {0}" },
                { "scene_motion.scenes.0", "膝立ち" },
                { "scene_motion.scenes.1", "ニプル" },
                { "scene_motion.scenes.2", "膝上" },
                { "scene_motion.scenes.3", "四つん這い" },
                { "scene_motion.scenes.4", "仰向け" },
                // Per-scene motion names (numeric scene index 0..4 -> numeric motion index 0..N-1)
                { "scene_motion.motions.0.0", "縦パイズリ 1" },
                { "scene_motion.motions.0.1", "縦パイズリ 2" },
                { "scene_motion.motions.0.2", "通常パイズリ" },
                { "scene_motion.motions.0.3", "小刻みズリ" },
                { "scene_motion.motions.0.4", "交互ズリ" },
                { "scene_motion.motions.0.5", "腕はさみ" },
                { "scene_motion.motions.1.0", "左" },
                { "scene_motion.motions.1.1", "右" },
                { "scene_motion.motions.2.0", "前後ズリ 1" },
                { "scene_motion.motions.2.1", "前後ズリ 2" },
                { "scene_motion.motions.2.2", "通常パイズリ" },
                { "scene_motion.motions.2.3", "小刻みズリ" },
                { "scene_motion.motions.2.4", "交互ズリ" },
                { "scene_motion.motions.2.5", "抱えズリ" },
                { "scene_motion.motions.2.6", "腕はさみ" },
                { "scene_motion.motions.2.7", "ノーハンド" },
                { "scene_motion.motions.3.0", "前後ズリ" },
                { "scene_motion.motions.3.1", "振り子" },
                { "scene_motion.motions.4.0", "交互ズリ" },
                { "scene_motion.motions.4.1", "通常パイズリ" },
                { "scene_motion.motions.4.2", "腰振り" },

                // === Tab 1: Auto Transition ===
                { "auto_transition.playlist_title", "プレイリスト" },
                { "auto_transition.loop", "ループ" },
                { "auto_transition.shuffle", "シャッフル" },
                { "auto_transition.auto_on", "自動遷移 ON" },
                { "auto_transition.auto_off", "自動遷移 OFF" },
                { "auto_transition.add_motion", "+  モーションを追加" },
                { "auto_transition.playlist_item_format", "{0}. {1}" },
                { "auto_transition.selected_none", "選択中の設定 (なし)" },
                { "auto_transition.selected_format", "選択中の設定 ({0}. {1})" },
                { "auto_transition.selected_locked_format", "選択中の設定 ({0}. {1})  ロック中" },
                { "auto_transition.speed_range", "速度範囲" },
                { "auto_transition.reach_time", "最高速度への到達時間" },
                { "auto_transition.transition_time", "移行までの時間" },
                { "auto_transition.range_bpm_format", "{0} 〜 {1} BPM" },
                { "auto_transition.range_sec_format", "{0} 〜 {1} 秒" },
                { "auto_transition.speed_curve_title", "速度の遷移" },
                { "auto_transition.max_bpm_axis_format", "{0} BPM" },
                { "auto_transition.decelerate_after_peak", "最高速度到達後に減速" },
                { "auto_transition.picker_title_format", "モーションを追加 ({0})" },
                { "auto_transition.picker_close", "閉じる ×" },
                { "auto_transition.curves.s_curve", "S字カーブ" },
                { "auto_transition.curves.gradual_accel", "徐々に加速" },
                { "auto_transition.curves.late_sharp_accel", "後半急加速" },
                { "auto_transition.curves.stepped_accel", "階段式に加速" },
                { "auto_transition.curves.linear_accel", "一定速度で加速" },

                // === Tab 2: Character Appearance ===
                { "character.outfit_header", "衣装" },
                { "character.outfit_parts_label", "衣装パーツ" },
                { "character.hair_header", "髪型" },
                { "character.hair_parts_label", "髪型パーツ" },
                { "character.body_header", "体型" },
                { "character.hair_color", "髪色" },
                { "character.eye_color", "瞳の色" },
                { "character.reset", "リセット" },
                { "character.outfits.0", "デフォルト" },
                { "character.outfits.1", "ルナベル" },
                { "character.outfits.2", "ナッツバニー" },
                { "character.outfits.3", "ウィッチ" },
                { "character.outfits.4", "リリアマーレ" },
                { "character.hairs.0", "デフォルト" },
                { "character.hairs.1", "シルキーロング" },
                { "character.hairs.2", "ポニーテール" },
                { "character.hairs.3", "クラゲロング" },
                { "character.hairs.4", "くせ毛ボブ" },
                { "character.hairs.5", "さらさらショート" },
                { "character.body_variants.0", "体型 1" },
                { "character.body_variants.1", "体型 2" },
                { "character.body_variants.2", "体型 3" },
                { "character.parts.ear_human", "人耳" },
                { "character.parts.ear_cow", "牛耳" },
                { "character.parts.ear_elf", "エルフ耳" },
                { "character.parts.ear_cat", "猫耳" },
                { "character.parts.fox_ear", "狐耳" },
                { "character.parts.horn_small", "角(小)" },
                { "character.parts.horn_big", "角(大)" },
                { "character.parts.cowtail", "牛尻尾" },
                { "character.parts.cattail", "猫尻尾" },
                { "character.parts.fox_tail", "狐尻尾" },
                { "character.parts.bolero", "ボレロ" },
                { "character.parts.tops", "トップス" },
                { "character.parts.apron", "エプロン" },
                { "character.parts.skirt", "スカート" },
                { "character.parts.inner", "インナー" },
                { "character.parts.socks", "ソックス" },
                { "character.parts.shoes", "シューズ" },
                { "character.parts.ribbon", "リボン" },
                { "character.parts.choker", "チョーカー" },
                { "character.parts.cuffs", "カフス" },
                { "character.parts.belt", "ベルト" },
                { "character.parts.cap", "キャップ" },
                { "character.parts.hairpin", "ヘアピン" },
                { "character.parts.glasses", "メガネ" },
                { "character.parts.necktie", "ネクタイ" },
                { "character.parts.bunny_ear", "うさ耳" },
                { "character.parts.bunny_tail", "うさ尻尾" },
                { "character.parts.cape", "ケープ" },
                { "character.parts.hat", "帽子" },
                { "character.hair_parts.bangs", "前髪" },
                { "character.hair_parts.side", "サイド髪" },
                { "character.hair_parts.wisp", "後れ毛" },
                { "character.hair_parts.back_hair", "後ろ髪" },
                { "character.hair_parts.tail", "テール" },
                { "character.hair_parts.bun", "お団子" },
                { "character.hair_parts.ahoge", "アホ毛" },
                { "character.hair_parts.ornament", "髪飾り" },
                { "character.hair_parts.hair_hairpin", "ヘアピン" },
                { "character.hair_parts.hair_ear", "耳" },

                // === Tab 3: Advanced Settings ===
                { "advanced.common.on", "ON" },
                { "advanced.common.off", "OFF" },
                { "advanced.save.header", "セーブ" },
                { "advanced.save.save_button", "保存" },
                { "advanced.save.load_button", "読込" },
                { "advanced.save.slot_title_format", "スロット {0}" },
                { "advanced.save.empty", "空きデータ" },
                { "advanced.save.overwrite_title", "上書きの確認" },
                { "advanced.save.overwrite_prompt_format", "スロット {0} のデータを上書きしますか？" },
                { "advanced.save.overwrite_timestamp_format", "保存日時: {0}" },
                { "advanced.save.overwrite_cancel", "キャンセル" },
                { "advanced.save.overwrite_confirm", "上書き保存" },
                { "advanced.eye_gaze.header", "視線追従" },
                { "advanced.partner_display.header", "パートナー表示" },
                { "advanced.partner_display.normal", "通常" },
                { "advanced.partner_display.translucent", "半透明" },
                { "advanced.partner_display.hidden", "非表示" },
                { "advanced.voice_interval.header", "ボイスの間隔" },
                { "advanced.voice_interval.range_sec_format", "{0} 〜 {1} 秒" },
                { "advanced.brightness.header", "明るさ" },
                { "advanced.brightness.lv1", "1" },
                { "advanced.brightness.lv2", "2" },
                { "advanced.brightness.lv3", "3" },
                { "advanced.brightness.lv4", "4" },
                { "advanced.volume.header", "ボリューム設定" },
                { "advanced.volume.main", "メイン音量" },
                { "advanced.volume.voice", "ボイス音量" },
                { "advanced.volume.se", "SE音量" },
                { "advanced.quality.header", "品質" },
                { "advanced.quality.low", "低" },
                { "advanced.quality.medium", "中" },
                { "advanced.quality.high", "高" },
                { "advanced.quality.very_high", "最高" },
                { "advanced.device.header", "連動機器" },
                { "advanced.device.run_start", "動作開始" },
                { "advanced.device.run_stop", "動作停止" },
                { "advanced.device.status_prefix", "接続状態 :" },
                { "advanced.device.status_disconnected", "未接続" },
                { "advanced.device.status_connected", "接続中" },
                { "advanced.device.status_running", "動作中" },
                { "advanced.device.delay_readout_format", "現在のディレイ : {0}" },
                { "advanced.device.delay_label", "ディレイ設定" },
                { "advanced.language.header", "言語・字幕" },
                { "advanced.language.language_label", "言語" },
                { "advanced.language.subtitle_label", "ボイス字幕" },
                { "advanced.reset_button", "設定をリセット" },

                // === VR Controller Guide UI (Left & Right Hands x Menu Closed / Menu Open) ===
                { "controller.left.menu_open.header", "左手操作（メニュー中）" },
                { "controller.left.menu_open.row0_key", "グリップ" },
                { "controller.left.menu_open.row0_desc", "メニューを掴んで移動" },
                { "controller.left.menu_open.row1_key", "トリガー" },
                { "controller.left.menu_open.row1_desc", "UI ボタン決定" },
                { "controller.left.menu_open.row2_key", "スティック押込" },
                { "controller.left.menu_open.row2_desc", "メニューを閉じる" },

                { "controller.left.menu_closed.header", "左手操作ガイド" },
                { "controller.left.menu_closed.row0_key", "グリップ" },
                { "controller.left.menu_closed.row0_desc", "空間を掴んで移動" },
                { "controller.left.menu_closed.row1_key", "トリガー" },
                { "controller.left.menu_closed.row1_desc", "10秒演出 / 2連で即発射" },
                { "controller.left.menu_closed.row2_key", "X / Y" },
                { "controller.left.menu_closed.row2_desc", "次 / 前のモーション" },
                { "controller.left.menu_closed.row2_desc_auto", "自動遷移中は無効" },
                { "controller.left.menu_closed.row3_key", "スティック押込" },
                { "controller.left.menu_closed.row3_desc", "メニューを開く" },
                { "controller.left.menu_closed.row4_key", "スティック上下" },
                { "controller.left.menu_closed.row4_desc", "速度 (BPM) 増減" },
                { "controller.left.menu_closed.row4_desc_auto", "自動遷移中は無効" },

                { "controller.right.menu_open.header", "右手操作（メニュー中）" },
                { "controller.right.menu_open.row0_key", "グリップ" },
                { "controller.right.menu_open.row0_desc", "メニューを掴んで移動" },
                { "controller.right.menu_open.row1_key", "トリガー" },
                { "controller.right.menu_open.row1_desc", "UI ボタン決定" },
                { "controller.right.menu_open.row2_key", "スティック上下" },
                { "controller.right.menu_open.row2_desc", "UI スクロール" },
                { "controller.right.menu_open.row3_key", "ホーム長押し" },
                { "controller.right.menu_open.row3_desc", "初期視点リセット" },

                { "controller.right.menu_closed.header", "右手操作ガイド" },
                { "controller.right.menu_closed.row0_key", "グリップ" },
                { "controller.right.menu_closed.row0_desc", "空間を掴んで移動" },
                { "controller.right.menu_closed.row1_key", "トリガー" },
                { "controller.right.menu_closed.row1_desc", "10秒演出 / 2連で即発射" },
                { "controller.right.menu_closed.row2_key", "A / B" },
                { "controller.right.menu_closed.row2_desc", "次 / 前のシーン" },
                { "controller.right.menu_closed.row2_desc_auto", "自動遷移中は無効" },
                { "controller.right.menu_closed.row3_key", "スティック" },
                { "controller.right.menu_closed.row3_desc", "カメラ上下・左右回転" },
                { "controller.right.menu_closed.stick_click_key", "スティック押込" },
                { "controller.right.menu_closed.stick_click_desc", "付着を消去" },
                { "controller.right.menu_closed.row4_key", "ホーム長押し" },
                { "controller.right.menu_closed.row4_desc", "初期視点リセット" }
            };
        }
    }
}
