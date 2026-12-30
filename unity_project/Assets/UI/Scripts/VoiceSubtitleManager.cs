using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace VRGame.UI
{
    /// <summary>
    /// Separate external JSON loader for voice subtitles:
    ///   - PC / SteamVR (non-Quest): StreamingAssets/Localization/subtitles/&lt;languageCode&gt;.json
    ///   - Meta Quest 3: persistentDataPath/Localization/subtitles/&lt;languageCode&gt;.json -> StreamingAssets fallback
    ///
    /// Simple 1-clip = 1-string format inside "subtitles":
    ///   "normal_1": "セリフテキスト"
    /// Empty string "" hides subtitles cleanly for that clip (e.g. short breathing clips).
    /// </summary>
    public static class VoiceSubtitleManager
    {
        public static readonly string[] CanonicalVoiceClipIds =
        {
            "normal_1", "normal_2", "normal_3", "normal_4", "normal_5", "normal_6", "normal_7", "normal_8",
            "change_1", "change_2",
            "changed_1", "changed_2",
            "continue_1", "continue_2", "continue_3",
            "outburst_1", "outburst_2", "outburst_3",
            "climax_1", "climax_2", "climax_3",
            "finish_1", "finish_2", "finish_3",
            "n_normal_1", "n_normal_2", "n_normal_3",
            "n_change_1", "n_change_2",
            "n_outburst_1", "n_outburst_2",
            "n_climax_1", "n_climax_2",
            "n_finish_1", "n_finish_2"
        };

        public static bool IsIdlingClipId(string clipId)
        {
            if (string.IsNullOrEmpty(clipId))
                return false;
            return clipId.StartsWith("idling_", StringComparison.OrdinalIgnoreCase) ||
                   clipId.StartsWith("n_idling_", StringComparison.OrdinalIgnoreCase);
        }

        private static readonly Dictionary<string, string> ActiveSubtitles =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static bool _loaded;
        private static string _activeLanguageCode = UiLocalizationManager.DefaultLanguageCode;
        private static string _activeSourcePath = string.Empty;
        private static string _speakerName = string.Empty;
        private static string _lastError = string.Empty;

        public static event Action OnSubtitlesReloaded;

        public static bool IsLoaded => _loaded;
        public static string ActiveLanguageCode => _activeLanguageCode;
        public static string ActiveSourcePath => _activeSourcePath;
        public static string SpeakerName => _speakerName;
        public static string LastError => _lastError;
        public static int LoadedClipEntryCount => ActiveSubtitles.Count;

        public static void EnsureLoaded()
        {
            if (!_loaded)
                LoadForLanguage(UiLocalizationManager.ActiveLanguageCode, null);
        }

        public static void LoadForLanguage(string languageCode, string testLocalizationDirOverride = null)
        {
            _loaded = true;
            ActiveSubtitles.Clear();
            _speakerName = string.Empty;
            _lastError = string.Empty;
            _activeSourcePath = string.Empty;
            _activeLanguageCode = string.IsNullOrEmpty(languageCode)
                ? UiLocalizationManager.DefaultLanguageCode
                : languageCode.Trim();

            string resolvedPath = ResolveSubtitlePath(_activeLanguageCode, testLocalizationDirOverride);
            if (string.IsNullOrEmpty(resolvedPath) &&
                !string.Equals(_activeLanguageCode, UiLocalizationManager.DefaultLanguageCode, StringComparison.OrdinalIgnoreCase))
            {
                // If no dedicated subtitles/<lang>.json exists yet, fall back cleanly to subtitles/ja.json
                resolvedPath = ResolveSubtitlePath(UiLocalizationManager.DefaultLanguageCode, testLocalizationDirOverride);
            }

            if (!string.IsNullOrEmpty(resolvedPath))
            {
                string raw = UiLocalizationManager.TryReadTextFileOrStreamingAsset(resolvedPath);
                if (!string.IsNullOrEmpty(raw))
                {
                    if (TryParseSubtitleJson(raw, resolvedPath))
                        _activeSourcePath = resolvedPath;
                }
            }

            Debug.Log(
                $"VOICE_SUB_LOADED: lang='{_activeLanguageCode}' entries={ActiveSubtitles.Count} " +
                $"speaker='{_speakerName}' source='{_activeSourcePath}' error='{_lastError}'");

            NotifyReloaded();
        }

        public static bool LoadFromFileForTesting(string filePath)
        {
            _loaded = true;
            ActiveSubtitles.Clear();
            _speakerName = string.Empty;
            _lastError = string.Empty;
            _activeSourcePath = string.Empty;

            bool ok = false;
            if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
            {
                string raw = UiLocalizationManager.TryReadUtf8File(filePath);
                if (!string.IsNullOrEmpty(raw))
                {
                    ok = TryParseSubtitleJson(raw, filePath);
                    if (ok) _activeSourcePath = filePath;
                }
            }
            else
            {
                _lastError = $"Subtitle file not found: '{filePath}'";
            }

            NotifyReloaded();
            return ok;
        }

        /// <summary>
        /// Returns the active subtitle text for clipId (or empty string if none/silent/idling).
        /// Normal and n-series idling clips never show subtitles.
        /// </summary>
        public static string GetSubtitleText(string clipId)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(clipId) || IsIdlingClipId(clipId))
                return string.Empty;

            return ActiveSubtitles.TryGetValue(clipId, out string text) && !string.IsNullOrEmpty(text)
                ? text
                : string.Empty;
        }

        private static string ResolveSubtitlePath(string langCode, string testLocalizationDirOverride)
        {
            string fileName = langCode + ".json";
            if (!string.IsNullOrEmpty(testLocalizationDirOverride))
            {
                string p = Path.Combine(testLocalizationDirOverride, UiLocalizationManager.SubtitlesFolderName, fileName);
                return File.Exists(p) ? p : string.Empty;
            }

            // Quest-only external override folder
            if (UiLocalizationManager.IsQuestExternalOverrideEnabled())
            {
                string questPath = Path.Combine(
                    UiLocalizationManager.GetQuestPersistentLocalizationDir(),
                    UiLocalizationManager.SubtitlesFolderName,
                    fileName);
                if (File.Exists(questPath))
                    return questPath;
            }

            // Default shipped StreamingAssets/Localization/subtitles/<lang>.json (ONLY source on PC / SteamVR)
            string streamingPath = Path.Combine(
                UiLocalizationManager.GetStreamingLocalizationDir(),
                UiLocalizationManager.SubtitlesFolderName,
                fileName);
            if (streamingPath.Contains("://") || File.Exists(streamingPath))
                return streamingPath;

            return string.Empty;
        }

        private static void NotifyReloaded()
        {
            try
            {
                OnSubtitlesReloaded?.Invoke();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        public static bool TryParseSubtitleFileToDictionary(string filePath, Dictionary<string, string> output, out string speakerName)
        {
            speakerName = string.Empty;
            if (output == null || string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                return false;

            string raw = UiLocalizationManager.TryReadUtf8File(filePath);
            if (string.IsNullOrEmpty(raw))
                return false;

            try
            {
                var parser = new SubtitleJsonParser(raw);
                parser.ParseRoot(output, out speakerName);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"VOICE_SUB_WARN: Could not parse '{filePath}': {ex.Message}");
                return false;
            }
        }

        private static bool TryParseSubtitleJson(string rawJson, string sourceLabel)
        {
            try
            {
                var parser = new SubtitleJsonParser(rawJson);
                parser.ParseRoot(ActiveSubtitles, out _speakerName);
                return true;
            }
            catch (Exception ex)
            {
                _lastError = $"Invalid subtitle JSON in '{sourceLabel}': {ex.Message}";
                Debug.LogError($"VOICE_SUB_ERROR: {_lastError}");
                ActiveSubtitles.Clear();
                return false;
            }
        }

        /// <summary>
        /// Zero-dependency JSON parser supporting meta.speakerName + "subtitles": { "clipId": "text" }.
        /// </summary>
        private struct SubtitleJsonParser
        {
            private readonly string _src;
            private int _pos;

            public SubtitleJsonParser(string src)
            {
                _src = src ?? string.Empty;
                _pos = (_src.Length > 0 && _src[0] == '\uFEFF') ? 1 : 0;
            }

            public void ParseRoot(Dictionary<string, string> output, out string speakerName)
            {
                speakerName = string.Empty;
                SkipWsAndComments();
                Expect('{');
                SkipWsAndComments();
                if (Peek() == '}') { _pos++; return; }

                while (true)
                {
                    SkipWsAndComments();
                    string key = ParseString();
                    SkipWsAndComments();
                    Expect(':');
                    SkipWsAndComments();

                    if (string.Equals(key, "meta", StringComparison.Ordinal))
                    {
                        speakerName = ParseMetaObject();
                    }
                    else if (string.Equals(key, "subtitles", StringComparison.Ordinal))
                    {
                        ParseSubtitlesObject(output);
                    }
                    else if (Peek() == '"')
                    {
                        // Also accept flat clip entries at root level if someone omits "subtitles" wrapper
                        output[key] = ParseString();
                    }
                    else
                    {
                        SkipValue();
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
                    if (sep == '}') { _pos++; return; }
                    throw new FormatException($"Expected ',' or '}}' at index {_pos}.");
                }
            }

            private string ParseMetaObject()
            {
                string speaker = string.Empty;
                Expect('{');
                SkipWsAndComments();
                if (Peek() == '}') { _pos++; return speaker; }

                while (true)
                {
                    SkipWsAndComments();
                    string k = ParseString();
                    SkipWsAndComments();
                    Expect(':');
                    SkipWsAndComments();
                    if (string.Equals(k, "speakerName", StringComparison.Ordinal) && Peek() == '"')
                        speaker = ParseString();
                    else
                        SkipValue();

                    SkipWsAndComments();
                    char sep = Peek();
                    if (sep == ',')
                    {
                        _pos++;
                        SkipWsAndComments();
                        if (Peek() == '}') { _pos++; return speaker; }
                        continue;
                    }
                    if (sep == '}') { _pos++; return speaker; }
                    throw new FormatException($"Expected ',' or '}}' in meta at index {_pos}.");
                }
            }

            private void ParseSubtitlesObject(Dictionary<string, string> output)
            {
                Expect('{');
                SkipWsAndComments();
                if (Peek() == '}') { _pos++; return; }

                while (true)
                {
                    SkipWsAndComments();
                    string clipId = ParseString();
                    SkipWsAndComments();
                    Expect(':');
                    SkipWsAndComments();

                    if (Peek() == '"')
                        output[clipId] = ParseString();
                    else
                        SkipValue();

                    SkipWsAndComments();
                    char sep = Peek();
                    if (sep == ',')
                    {
                        _pos++;
                        SkipWsAndComments();
                        if (Peek() == '}') { _pos++; return; }
                        continue;
                    }
                    if (sep == '}') { _pos++; return; }
                    throw new FormatException($"Expected ',' or '}}' in subtitles at index {_pos}.");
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
                        if (_pos >= _src.Length) throw new FormatException("Unterminated escape.");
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
                                if (_pos + 4 > _src.Length) throw new FormatException("Invalid \\u escape.");
                                sb.Append((char)Convert.ToInt32(_src.Substring(_pos, 4), 16));
                                _pos += 4;
                                break;
                            default:
                                throw new FormatException($"Unknown escape '\\{esc}'.");
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                throw new FormatException("Unterminated string.");
            }

            private void SkipValue()
            {
                char c = Peek();
                if (c == '"') { ParseString(); return; }
                if (c == '{' || c == '[')
                {
                    char open = c, close = c == '{' ? '}' : ']';
                    _pos++;
                    int depth = 1;
                    while (_pos < _src.Length && depth > 0)
                    {
                        char ch = _src[_pos++];
                        if (ch == '"') { _pos--; ParseString(); }
                        else if (ch == open) depth++;
                        else if (ch == close) depth--;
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
                if (_pos >= _src.Length) throw new FormatException("Unexpected end of subtitle JSON.");
                return _src[_pos];
            }

            private void Expect(char expected)
            {
                if (_pos >= _src.Length || _src[_pos] != expected)
                    throw new FormatException($"Expected '{expected}' at index {_pos}.");
                _pos++;
            }
        }
    }
}
