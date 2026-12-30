using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace VRGame.UI
{
    /// <summary>
    /// Separate external JSON loader for voice subtitles:
    ///   - Non-Quest (Windows PC / Editor): StreamingAssets/Localization/subtitles/&lt;languageCode&gt;.json ONLY
    ///   - Quest (Android Player): persistentDataPath/Localization/subtitles/&lt;languageCode&gt;.json -> StreamingAssets fallback
    ///
    /// Supports TWO translator-friendly formats per voice clipId inside "subtitles":
    ///   1) Simple string:  "normal_1": "セリフテキスト"
    ///   2) Timed cue list: "normal_1": [ { "start": 0.0, "end": 2.5, "text": "前半" }, { "start": 2.5, "end": 5.5, "text": "後半" } ]
    /// Empty string "" hides subtitles cleanly for that clip (e.g. short breathing clips).
    /// </summary>
    public static class VoiceSubtitleManager
    {
        public readonly struct TimedCue
        {
            public readonly float StartSec;
            public readonly float EndSec;
            public readonly string Text;

            public TimedCue(float startSec, float endSec, string text)
            {
                StartSec = startSec;
                EndSec = endSec;
                Text = text ?? string.Empty;
            }
        }

        private sealed class ClipSubtitleData
        {
            public string simpleText;
            public List<TimedCue> cues;
        }

        public static readonly string[] CanonicalVoiceClipIds =
        {
            "normal_1", "normal_2", "normal_3", "normal_4", "normal_5", "normal_6", "normal_7", "normal_8",
            "change_1", "change_2",
            "changed_1", "changed_3",
            "continue_1", "continue_2", "continue_3",
            "outburst_1", "outburst_2", "outburst_3",
            "climax_1", "climax_2", "climax_3",
            "finish_1", "finish_2", "finish_3",
            "idling_1", "idling_2", "idling_3",
            "n_normal_1", "n_normal_2", "n_normal_3",
            "n_change_1", "n_change_2",
            "n_outburst_1", "n_outburst_2",
            "n_climax_1", "n_climax_2",
            "n_finish_1", "n_finish_2",
            "n_idling_1", "n_idling_2", "n_idling_3"
        };

        private static readonly Dictionary<string, ClipSubtitleData> ActiveSubtitles =
            new Dictionary<string, ClipSubtitleData>(StringComparer.OrdinalIgnoreCase);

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
        /// Returns the active subtitle text for clipId at clipTimeSec (or empty string if none/silent).
        /// </summary>
        public static string GetSubtitleText(string clipId, float clipTimeSec)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(clipId))
                return string.Empty;

            if (!ActiveSubtitles.TryGetValue(clipId, out ClipSubtitleData data) || data == null)
                return string.Empty;

            if (data.cues != null && data.cues.Count > 0)
            {
                for (int i = 0; i < data.cues.Count; i++)
                {
                    TimedCue cue = data.cues[i];
                    if (clipTimeSec >= cue.StartSec - 0.001f && (cue.EndSec <= cue.StartSec || clipTimeSec <= cue.EndSec + 0.001f))
                        return cue.Text;
                }
                return string.Empty;
            }

            return data.simpleText ?? string.Empty;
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

            // Default shipped StreamingAssets/Localization/subtitles/<lang>.json (ONLY source on non-Quest!)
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
        /// Zero-dependency JSON parser supporting meta.speakerName + "subtitles": { clipId: "text" | [ {start, end, text}, ... ] }.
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

            public void ParseRoot(Dictionary<string, ClipSubtitleData> output, out string speakerName)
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
                    else
                    {
                        // Also accept flat clip entries at root level if someone omits "subtitles" wrapper
                        char c = Peek();
                        if (c == '"')
                        {
                            output[key] = new ClipSubtitleData { simpleText = ParseString() };
                        }
                        else if (c == '[')
                        {
                            output[key] = new ClipSubtitleData { cues = ParseCueArray() };
                        }
                        else
                        {
                            SkipValue();
                        }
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

            private void ParseSubtitlesObject(Dictionary<string, ClipSubtitleData> output)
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

                    char c = Peek();
                    if (c == '"')
                    {
                        output[clipId] = new ClipSubtitleData { simpleText = ParseString() };
                    }
                    else if (c == '[')
                    {
                        output[clipId] = new ClipSubtitleData { cues = ParseCueArray() };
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
                    throw new FormatException($"Expected ',' or '}}' in subtitles at index {_pos}.");
                }
            }

            private List<TimedCue> ParseCueArray()
            {
                var list = new List<TimedCue>(4);
                Expect('[');
                SkipWsAndComments();
                if (Peek() == ']') { _pos++; return list; }

                while (true)
                {
                    SkipWsAndComments();
                    if (Peek() == '{')
                        list.Add(ParseCueObject());
                    else
                        SkipValue();

                    SkipWsAndComments();
                    char sep = Peek();
                    if (sep == ',')
                    {
                        _pos++;
                        SkipWsAndComments();
                        if (Peek() == ']') { _pos++; return list; }
                        continue;
                    }
                    if (sep == ']') { _pos++; return list; }
                    throw new FormatException($"Expected ',' or ']' in cue array at index {_pos}.");
                }
            }

            private TimedCue ParseCueObject()
            {
                float start = 0f, end = 0f;
                string text = string.Empty;
                Expect('{');
                SkipWsAndComments();
                if (Peek() == '}') { _pos++; return new TimedCue(0f, 0f, string.Empty); }

                while (true)
                {
                    SkipWsAndComments();
                    string k = ParseString();
                    SkipWsAndComments();
                    Expect(':');
                    SkipWsAndComments();

                    if (string.Equals(k, "start", StringComparison.Ordinal))
                        start = ParseFloat();
                    else if (string.Equals(k, "end", StringComparison.Ordinal))
                        end = ParseFloat();
                    else if (string.Equals(k, "text", StringComparison.Ordinal) && Peek() == '"')
                        text = ParseString();
                    else
                        SkipValue();

                    SkipWsAndComments();
                    char sep = Peek();
                    if (sep == ',')
                    {
                        _pos++;
                        SkipWsAndComments();
                        if (Peek() == '}') { _pos++; break; }
                        continue;
                    }
                    if (sep == '}') { _pos++; break; }
                    throw new FormatException($"Expected ',' or '}}' in cue object at index {_pos}.");
                }
                return new TimedCue(start, end, text);
            }

            private float ParseFloat()
            {
                int start = _pos;
                while (_pos < _src.Length)
                {
                    char c = _src[_pos];
                    if ((c >= '0' && c <= '9') || c == '.' || c == '-' || c == '+' || c == 'e' || c == 'E')
                        _pos++;
                    else
                        break;
                }
                string token = _src.Substring(start, _pos - start);
                return float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out float val) ? val : 0f;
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
