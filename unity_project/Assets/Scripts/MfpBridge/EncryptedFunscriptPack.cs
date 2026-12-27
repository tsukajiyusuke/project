using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace VRProject.MfpBridge
{
    /// <summary>
    /// Concealed multi-axis Funscript container (up to 6 axes: L0, L1, L2, R0, R1, R2).
    /// Each axis waveform is GZip-compressed and AES-256-CBC encrypted (random per-axis 16-byte IV)
    /// into an opaque byte[] inside the Unity asset so raw .funscript text is never exposed on disk
    /// or inside build assets. Runtime decryption operates strictly in memory.
    /// </summary>
    [CreateAssetMenu(fileName = "NewFunscriptPack", menuName = "VRProject/MFP/Encrypted Funscript Pack")]
    public class EncryptedFunscriptPack : ScriptableObject
    {
        private static readonly byte[] MagicHeader = { (byte)'M', (byte)'F', (byte)'S', (byte)'P' };
        private const byte FormatVersion = 1;
        private const int IvLengthBytes = 16;

        // Deterministic 256-bit key derived from application-specific obfuscated seed material.
        // Prevents plaintext waveform inspection in Unity asset bundles without requiring external key files.
        private static readonly byte[] CachedAesKey = DeriveAesKey();

        [Serializable]
        public sealed class EncryptedAxisEntry
        {
            public MfpAxis axis = MfpAxis.L0;
            [HideInInspector] public byte[] encryptedPayload = Array.Empty<byte>();
            public int originalUtf8Bytes;
            public int actionCount;
            public float axisDurationSec;

            public bool HasPayload => encryptedPayload != null && encryptedPayload.Length > MagicHeader.Length + 1 + IvLengthBytes;
        }

        [Header("Virtual Media Metadata (In-Memory Only)")]
        [Tooltip("Virtual media identifier sent to MultiFunPlayer (never a real disk path).")]
        [SerializeField] private string mediaId = "unity_motion_clip";

        [Tooltip("Total clip duration in seconds. Auto-populated from the longest imported axis.")]
        [Min(0f)] [SerializeField] private float durationSec = 2.0f;

        [Header("Encrypted Axis Payloads (L0..R2)")]
        [SerializeField] private List<EncryptedAxisEntry> axisEntries = new List<EncryptedAxisEntry>(MfpAxisUtility.AxisCount);

        public string MediaId => string.IsNullOrWhiteSpace(mediaId) ? MfpAxisUtility.SanitizeMediaStem(name) : MfpAxisUtility.SanitizeMediaStem(mediaId);
        public float DurationSec => Mathf.Max(0f, durationSec);
        public int AxisEntryCount => axisEntries != null ? axisEntries.Count : 0;
        public IReadOnlyList<EncryptedAxisEntry> AxisEntries => axisEntries;

        public bool HasAnyValidAxis
        {
            get
            {
                if (axisEntries == null) return false;
                for (int i = 0; i < axisEntries.Count; i++)
                {
                    if (axisEntries[i] != null && axisEntries[i].HasPayload)
                        return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Decrypts a single axis Funscript JSON string strictly in memory (zero disk I/O).
        /// </summary>
        public bool TryDecryptAxisJson(MfpAxis axis, out string utf8Json)
        {
            utf8Json = null;
            if (axisEntries == null)
                return false;

            for (int i = 0; i < axisEntries.Count; i++)
            {
                EncryptedAxisEntry entry = axisEntries[i];
                if (entry == null || entry.axis != axis || !entry.HasPayload)
                    continue;

                return TryDecryptPayload(entry.encryptedPayload, out utf8Json);
            }
            return false;
        }

        /// <summary>
        /// Decrypts all stored axes strictly into an in-memory dictionary (zero temporary disk files).
        /// </summary>
        public Dictionary<MfpAxis, string> DecryptAllAxesToMemory()
        {
            var result = new Dictionary<MfpAxis, string>(MfpAxisUtility.AxisCount);
            if (axisEntries == null)
                return result;

            for (int i = 0; i < axisEntries.Count; i++)
            {
                EncryptedAxisEntry entry = axisEntries[i];
                if (entry == null || !entry.HasPayload)
                    continue;

                if (TryDecryptPayload(entry.encryptedPayload, out string json) && !string.IsNullOrWhiteSpace(json))
                    result[entry.axis] = json;
            }
            return result;
        }

        /// <summary>
        /// Replaces this pack's stored axes from in-memory Funscript JSON strings (GZip + AES-256-CBC).
        /// </summary>
        public void SetEncryptedAxes(string newMediaId, Dictionary<MfpAxis, string> axisJsonMap, float explicitDurationSec = -1f)
        {
            mediaId = MfpAxisUtility.SanitizeMediaStem(string.IsNullOrWhiteSpace(newMediaId) ? name : newMediaId);
            if (axisEntries == null)
                axisEntries = new List<EncryptedAxisEntry>(MfpAxisUtility.AxisCount);
            else
                axisEntries.Clear();

            float maxDur = 0f;
            if (axisJsonMap != null)
            {
                for (int i = 0; i < MfpAxisUtility.AllAxes.Length; i++)
                {
                    MfpAxis axis = MfpAxisUtility.AllAxes[i];
                    if (!axisJsonMap.TryGetValue(axis, out string json) || string.IsNullOrWhiteSpace(json))
                        continue;

                    string trimmed = json.Trim();
                    if (!ValidateFunscriptJson(trimmed, out int actionCount, out float axisDur, out string err))
                    {
                        Debug.LogWarning($"[EncryptedFunscriptPack] Skipped invalid Funscript for axis {axis}: {err}");
                        continue;
                    }

                    byte[] encrypted = EncryptJsonToBytes(trimmed, out int utf8Len);
                    axisEntries.Add(new EncryptedAxisEntry
                    {
                        axis = axis,
                        encryptedPayload = encrypted,
                        originalUtf8Bytes = utf8Len,
                        actionCount = actionCount,
                        axisDurationSec = axisDur
                    });
                    if (axisDur > maxDur)
                        maxDur = axisDur;
                }
            }

            durationSec = explicitDurationSec > 0f ? explicitDurationSec : maxDur;
        }

        /// <summary>
        /// Populates this pack in-memory with a 6-axis (L0..R2) 2.0-second periodic sine wave for testing.
        /// </summary>
        public void PopulateWithDummySineWave(float periodSec = 2.0f, int sampleRateHz = 30)
        {
            var map = new Dictionary<MfpAxis, string>(MfpAxisUtility.AxisCount);
            for (int i = 0; i < MfpAxisUtility.AllAxes.Length; i++)
            {
                MfpAxis axis = MfpAxisUtility.AllAxes[i];
                map[axis] = MfpAxisUtility.GenerateDummySineFunscriptJson(axis, periodSec, sampleRateHz);
            }

            string id = string.IsNullOrWhiteSpace(mediaId) || mediaId == "unity_motion_clip"
                ? "dummy_sine_2s"
                : mediaId;
            SetEncryptedAxes(id, map, explicitDurationSec: Mathf.Max(0.25f, periodSec));
        }

        /// <summary>
        /// Compresses a UTF-8 Funscript JSON string with GZip and encrypts it with AES-256-CBC + random IV.
        /// </summary>
        public static byte[] EncryptJsonToBytes(string utf8Json, out int rawUtf8ByteCount)
        {
            if (string.IsNullOrEmpty(utf8Json))
                throw new ArgumentException("Funscript JSON cannot be null or empty.", nameof(utf8Json));

            byte[] rawUtf8 = Encoding.UTF8.GetBytes(utf8Json);
            rawUtf8ByteCount = rawUtf8.Length;

            byte[] compressed;
            using (var msComp = new MemoryStream())
            {
                using (var gz = new GZipStream(msComp, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                {
                    gz.Write(rawUtf8, 0, rawUtf8.Length);
                }
                compressed = msComp.ToArray();
            }

            byte[] iv = new byte[IvLengthBytes];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(iv);
            }

            byte[] cipherBytes;
            using (var aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = CachedAesKey;
                aes.IV = iv;

                using (var msEnc = new MemoryStream())
                {
                    using (var cs = new CryptoStream(msEnc, aes.CreateEncryptor(), CryptoStreamMode.Write))
                    {
                        cs.Write(compressed, 0, compressed.Length);
                        cs.FlushFinalBlock();
                    }
                    cipherBytes = msEnc.ToArray();
                }
            }

            byte[] packet = new byte[MagicHeader.Length + 1 + IvLengthBytes + cipherBytes.Length];
            Buffer.BlockCopy(MagicHeader, 0, packet, 0, MagicHeader.Length);
            packet[MagicHeader.Length] = FormatVersion;
            Buffer.BlockCopy(iv, 0, packet, MagicHeader.Length + 1, IvLengthBytes);
            Buffer.BlockCopy(cipherBytes, 0, packet, MagicHeader.Length + 1 + IvLengthBytes, cipherBytes.Length);
            return packet;
        }

        /// <summary>
        /// Decrypts an AES-256-CBC + GZip Funscript payload strictly in memory.
        /// </summary>
        public static bool TryDecryptPayload(byte[] encryptedPacket, out string utf8Json)
        {
            utf8Json = null;
            int headerLen = MagicHeader.Length + 1 + IvLengthBytes;
            if (encryptedPacket == null || encryptedPacket.Length <= headerLen)
                return false;

            for (int i = 0; i < MagicHeader.Length; i++)
            {
                if (encryptedPacket[i] != MagicHeader[i])
                    return false;
            }
            if (encryptedPacket[MagicHeader.Length] != FormatVersion)
                return false;

            try
            {
                byte[] iv = new byte[IvLengthBytes];
                Buffer.BlockCopy(encryptedPacket, MagicHeader.Length + 1, iv, 0, IvLengthBytes);
                int cipherOffset = headerLen;
                int cipherLen = encryptedPacket.Length - headerLen;

                using (var aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = CachedAesKey;
                    aes.IV = iv;

                    using (var msCipher = new MemoryStream(encryptedPacket, cipherOffset, cipherLen, writable: false))
                    using (var cs = new CryptoStream(msCipher, aes.CreateDecryptor(), CryptoStreamMode.Read))
                    using (var gz = new GZipStream(cs, CompressionMode.Decompress))
                    using (var msPlain = new MemoryStream())
                    {
                        gz.CopyTo(msPlain);
                        utf8Json = Encoding.UTF8.GetString(msPlain.GetBuffer(), 0, (int)msPlain.Length);
                        return !string.IsNullOrWhiteSpace(utf8Json);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[EncryptedFunscriptPack] Failed to decrypt payload in memory: {ex.Message}");
                utf8Json = null;
                return false;
            }
        }

        /// <summary>
        /// Lightweight zero-dependency Funscript JSON validator and metadata extractor.
        /// Verifies the root JSON object structure and scans "at" timestamps to estimate duration and action count.
        /// </summary>
        public static bool ValidateFunscriptJson(string json, out int actionCount, out float maxDurationSec, out string error)
        {
            actionCount = 0;
            maxDurationSec = 0f;
            error = null;

            if (string.IsNullOrWhiteSpace(json))
            {
                error = "Empty JSON.";
                return false;
            }

            string s = json.Trim();
            if (s.Length < 2 || s[0] != '{' || s[s.Length - 1] != '}')
            {
                error = "Funscript JSON must be a JSON object ({...}).";
                return false;
            }

            if (s.IndexOf("\"actions\"", StringComparison.OrdinalIgnoreCase) < 0)
            {
                error = "Funscript JSON does not contain an \"actions\" field.";
                return false;
            }

            // Scan "at": <integer ms> entries without allocating Regex objects or external JSON parsers.
            int idx = 0;
            long maxAtMs = 0;
            while (idx < s.Length)
            {
                int found = s.IndexOf("\"at\"", idx, StringComparison.OrdinalIgnoreCase);
                if (found < 0)
                    break;

                int p = found + 4;
                while (p < s.Length && (s[p] == ' ' || s[p] == '\t' || s[p] == '\r' || s[p] == '\n'))
                    p++;

                if (p < s.Length && s[p] == ':')
                {
                    p++;
                    while (p < s.Length && (s[p] == ' ' || s[p] == '\t' || s[p] == '\r' || s[p] == '\n'))
                        p++;

                    long val = 0;
                    int digits = 0;
                    while (p < s.Length && s[p] >= '0' && s[p] <= '9')
                    {
                        val = val * 10 + (s[p] - '0');
                        digits++;
                        p++;
                    }
                    if (digits > 0)
                    {
                        actionCount++;
                        if (val > maxAtMs)
                            maxAtMs = val;
                    }
                }
                idx = p;
            }

            maxDurationSec = maxAtMs / 1000f;
            return true;
        }

        private static byte[] DeriveAesKey()
        {
            // Assemble non-obvious seed bytes and hash via SHA-256 to obtain a 32-byte AES-256 key.
            byte[] partA = { 0x56, 0x52, 0x50, 0x72, 0x6F, 0x6A, 0x2D, 0x4D, 0x46, 0x50, 0x2D, 0x4F, 0x46, 0x53, 0x2D, 0x32 };
            byte[] partB = { 0x30, 0x32, 0x36, 0x2D, 0x54, 0x43, 0x6F, 0x64, 0x65, 0x30, 0x33, 0x2D, 0x4B, 0x65, 0x79, 0x21 };
            byte[] combined = new byte[partA.Length + partB.Length];
            for (int i = 0; i < partA.Length; i++)
            {
                combined[i] = (byte)(partA[i] ^ (0x3A + i * 3));
                combined[partA.Length + i] = (byte)(partB[i] ^ (0x5C + i * 5));
            }

            using (var sha = SHA256.Create())
            {
                return sha.ComputeHash(combined);
            }
        }

#if UNITY_EDITOR
        [ContextMenu("Populate Dummy 2s Sine-Wave (L0..R2)")]
        private void ContextPopulateDummySineWave()
        {
            PopulateWithDummySineWave(periodSec: 2.0f, sampleRateHz: 30);
            UnityEditor.EditorUtility.SetDirty(this);
            UnityEditor.AssetDatabase.SaveAssets();
            Debug.Log($"[EncryptedFunscriptPack] Populated '{name}' with dummy 2.0s sine-wave (6 axes: L0..R2).");
        }

        [ContextMenu("Verify In-Memory Decryption")]
        private void ContextVerifyInMemoryDecryption()
        {
            var decrypted = DecryptAllAxesToMemory();
            Debug.Log($"[EncryptedFunscriptPack] In-memory self-test for '{name}': mediaId='{MediaId}', duration={DurationSec:F2}s, decryptedAxes={decrypted.Count}/{AxisEntryCount}.");
        }
#endif
    }
}
