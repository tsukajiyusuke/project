using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace VRProject.MfpBridge
{
    /// <summary>
    /// Platform gate that omits all external synced-device features (MultiFunPlayer OFS WebSocket,
    /// TCode UDP receiver, and Intiface Central Buttplug client) on Meta Quest 3 standalone (Android).
    /// PC / PCVR Standalone and Editor remain 100% unchanged.
    /// </summary>
    public static class MfpPlatformGuard
    {
        public static bool? QuestStandaloneOmitOverrideForTesting { get; set; }

        public static bool IsDeviceSyncOmitted =>
            QuestStandaloneOmitOverrideForTesting ?? (Application.platform == RuntimePlatform.Android);
    }

    /// <summary>
    /// Standard 6-axis TCode v0.3 / MultiFunPlayer axis identifiers.
    /// </summary>
    public enum MfpAxis
    {
        /// <summary>Linear stroke (primary axis: &lt;name&gt;.funscript).</summary>
        L0 = 0,
        /// <summary>Linear surge (&lt;name&gt;.surge.funscript).</summary>
        L1 = 1,
        /// <summary>Linear sway (&lt;name&gt;.sway.funscript).</summary>
        L2 = 2,
        /// <summary>Rotational twist (&lt;name&gt;.twist.funscript).</summary>
        R0 = 3,
        /// <summary>Rotational roll (&lt;name&gt;.roll.funscript).</summary>
        R1 = 4,
        /// <summary>Rotational pitch (&lt;name&gt;.pitch.funscript).</summary>
        R2 = 5
    }

    /// <summary>
    /// Axis naming conventions matching MultiFunPlayer's DeviceAxisUtils.FindAxesMatchingName
    /// and standard multi-axis Funscript file suffixes, plus dummy waveform generation.
    /// </summary>
    public static class MfpAxisUtility
    {
        public const int AxisCount = 6;

        public static readonly MfpAxis[] AllAxes =
        {
            MfpAxis.L0,
            MfpAxis.L1,
            MfpAxis.L2,
            MfpAxis.R0,
            MfpAxis.R1,
            MfpAxis.R2
        };

        private static readonly string[] AxisCodes =
        {
            "L0", "L1", "L2", "R0", "R1", "R2"
        };

        // Exact multi-axis Funscript suffixes recognized by MultiFunPlayer's default DeviceAxis patterns.
        private static readonly string[] AxisFileSuffixes =
        {
            "",        // L0 (stroke): <base>.funscript
            ".surge",  // L1
            ".sway",   // L2
            ".twist",  // R0
            ".roll",   // R1
            ".pitch"   // R2
        };

        public static string GetCode(MfpAxis axis)
        {
            int idx = (int)axis;
            return (idx >= 0 && idx < AxisCodes.Length) ? AxisCodes[idx] : "L0";
        }

        public static string GetFileSuffix(MfpAxis axis)
        {
            int idx = (int)axis;
            return (idx >= 0 && idx < AxisFileSuffixes.Length) ? AxisFileSuffixes[idx] : string.Empty;
        }

        /// <summary>
        /// Builds the virtual script filename sent in OFS funscript_change / funscript_remove events
        /// so MultiFunPlayer's OfsMediaSource maps each script automatically to its corresponding axis (L0..R2).
        /// </summary>
        public static string GetOfsScriptName(string mediaId, MfpAxis axis)
        {
            string stem = SanitizeMediaStem(mediaId);
            return stem + GetFileSuffix(axis) + ".funscript";
        }

        /// <summary>
        /// Parses a .funscript filename (e.g. "clip.pitch.funscript", "clip.L1.funscript", "clip.funscript")
        /// into its MfpAxis and shared base clip name.
        /// </summary>
        public static bool TryParseAxisFromFileName(string filePathOrName, out MfpAxis axis, out string baseName)
        {
            axis = MfpAxis.L0;
            baseName = string.Empty;

            if (string.IsNullOrWhiteSpace(filePathOrName))
                return false;

            string fileName = Path.GetFileName(filePathOrName);
            if (!fileName.EndsWith(".funscript", StringComparison.OrdinalIgnoreCase))
                return false;

            string stem = fileName.Substring(0, fileName.Length - ".funscript".Length);
            if (string.IsNullOrWhiteSpace(stem))
                return false;

            int dotIdx = stem.LastIndexOf('.');
            if (dotIdx > 0 && dotIdx < stem.Length - 1)
            {
                string suffix = stem.Substring(dotIdx + 1);
                if (TryParseSuffixToken(suffix, out MfpAxis parsedAxis))
                {
                    axis = parsedAxis;
                    baseName = stem.Substring(0, dotIdx);
                    return !string.IsNullOrWhiteSpace(baseName);
                }
            }

            // Standard primary axis (L0) has no axis suffix.
            axis = MfpAxis.L0;
            baseName = stem;
            return true;
        }

        private static bool TryParseSuffixToken(string token, out MfpAxis axis)
        {
            if (string.Equals(token, "stroke", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "l0", StringComparison.OrdinalIgnoreCase))
            {
                axis = MfpAxis.L0;
                return true;
            }
            if (string.Equals(token, "surge", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "l1", StringComparison.OrdinalIgnoreCase))
            {
                axis = MfpAxis.L1;
                return true;
            }
            if (string.Equals(token, "sway", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "l2", StringComparison.OrdinalIgnoreCase))
            {
                axis = MfpAxis.L2;
                return true;
            }
            if (string.Equals(token, "twist", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "r0", StringComparison.OrdinalIgnoreCase))
            {
                axis = MfpAxis.R0;
                return true;
            }
            if (string.Equals(token, "roll", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "r1", StringComparison.OrdinalIgnoreCase))
            {
                axis = MfpAxis.R1;
                return true;
            }
            if (string.Equals(token, "pitch", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "r2", StringComparison.OrdinalIgnoreCase))
            {
                axis = MfpAxis.R2;
                return true;
            }

            axis = MfpAxis.L0;
            return false;
        }

        public static string SanitizeMediaStem(string mediaId)
        {
            if (string.IsNullOrWhiteSpace(mediaId))
                return "unity_clip";

            string s = mediaId.Trim();
            if (s.EndsWith(".funscript", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(0, s.Length - ".funscript".Length);

            // Replace characters unsafe for virtual path/filename matching in MFP.
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                    sb.Append(c);
                else if (c == ' ')
                    sb.Append('_');
            }
            return sb.Length > 0 ? sb.ToString() : "unity_clip";
        }

        /// <summary>
        /// Generates a smooth, periodic sine-wave Funscript JSON string (default period 2.0s)
        /// for testing end-to-end WebSocket transmission and UDP TCode reception without real .funscript files.
        /// Each axis receives a distinct phase offset (60 deg apart) for unambiguous visual/numeric verification.
        /// </summary>
        public static string GenerateDummySineFunscriptJson(
            MfpAxis axis,
            float periodSec = 2.0f,
            int sampleRateHz = 30,
            float amplitude01 = 0.45f)
        {
            float dur = Mathf.Max(0.25f, periodSec);
            int hz = Mathf.Clamp(sampleRateHz, 10, 120);
            int steps = Mathf.Max(8, Mathf.RoundToInt(dur * hz));
            float amp = Mathf.Clamp(amplitude01, 0.05f, 0.50f);
            float phaseRad = ((int)axis) * (Mathf.PI / 3f); // 0, 60, 120, 180, 240, 300 deg

            var sb = new StringBuilder(steps * 24 + 96);
            sb.Append("{\"version\":\"1.0\",\"inverted\":false,\"range\":100,\"actions\":[");
            for (int i = 0; i <= steps; i++)
            {
                float tNorm = (float)i / steps;
                int atMs = Mathf.RoundToInt(tNorm * dur * 1000f);
                float wave = 0.5f + amp * Mathf.Sin(tNorm * Mathf.PI * 2f + phaseRad);
                int pos = Mathf.Clamp(Mathf.RoundToInt(wave * 100f), 0, 100);
                if (i > 0) sb.Append(',');
                sb.Append("{\"at\":");
                sb.Append(atMs.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"pos\":");
                sb.Append(pos.ToString(CultureInfo.InvariantCulture));
                sb.Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }
    }
}
