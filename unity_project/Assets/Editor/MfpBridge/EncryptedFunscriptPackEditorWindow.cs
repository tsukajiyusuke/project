#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using VRProject.MfpBridge;

namespace VRGame.Editor.MfpBridge
{
    /// <summary>
    /// Editor window and static importer for converting external .funscript files (outside Assets/)
    /// into encrypted EncryptedFunscriptPack ScriptableObjects, and generating 2s sine-wave test packs.
    /// Raw .funscript files never enter the Unity project or builds.
    /// </summary>
    public class EncryptedFunscriptPackEditorWindow : EditorWindow
    {
        public const string DefaultOutputAssetFolder = "Assets/Data/MfpFunscripts";

        private string _externalSourceFolder = string.Empty;
        private string _unityOutputFolder = DefaultOutputAssetFolder;
        private bool _recursiveScan = false;
        private float _dummyPeriodSec = 2.0f;
        private int _dummySampleRateHz = 30;
        private string _statusMessage = "Select an external folder containing .funscript files (kept outside Assets/), or generate a dummy 2s sine-wave pack.";

        [MenuItem("Tools/MFP Bridge/Funscript Pack Importer...")]
        public static void ShowWindow()
        {
            var win = GetWindow<EncryptedFunscriptPackEditorWindow>("MFP Funscript Pack Importer");
            win.minSize = new Vector2(460f, 320f);
            win.Show();
        }

        [MenuItem("Tools/MFP Bridge/Generate Dummy 2s Sine-Wave Pack")]
        public static void MenuGenerateDummySinePack()
        {
            EncryptedFunscriptPack pack = GenerateDummySinePackAsset(
                DefaultOutputAssetFolder + "/Dummy_Sine2s_Pack.asset",
                periodSec: 2.0f,
                sampleRateHz: 30);
            if (pack != null)
            {
                Selection.activeObject = pack;
                EditorGUIUtility.PingObject(pack);
                Debug.Log($"[MfpBridge] Generated dummy 2s sine-wave EncryptedFunscriptPack (L0..R2) at '{AssetDatabase.GetAssetPath(pack)}'.");
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("External .funscript -> EncryptedFunscriptPack Importer", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Imports multi-axis .funscript files (.funscript, .surge, .sway, .twist, .roll, .pitch) from a folder OUTSIDE Unity Assets/, " +
                "compressing (GZip) and encrypting (AES-256-CBC) them directly into ScriptableObject assets so raw scripts are never included in builds.",
                MessageType.Info);

            EditorGUILayout.Space(6f);

            EditorGUILayout.BeginHorizontal();
            _externalSourceFolder = EditorGUILayout.TextField("External Source Folder", _externalSourceFolder);
            if (GUILayout.Button("Browse...", GUILayout.Width(80f)))
            {
                string picked = EditorUtility.OpenFolderPanel("Select External Funscript Folder", _externalSourceFolder, string.Empty);
                if (!string.IsNullOrEmpty(picked))
                    _externalSourceFolder = picked;
            }
            EditorGUILayout.EndHorizontal();

            _unityOutputFolder = EditorGUILayout.TextField("Unity Output Folder", _unityOutputFolder);
            _recursiveScan = EditorGUILayout.Toggle("Include Subfolders", _recursiveScan);

            EditorGUILayout.Space(4f);
            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(_externalSourceFolder) || !Directory.Exists(_externalSourceFolder)))
            {
                if (GUILayout.Button("Batch Convert External Folder -> EncryptedFunscriptPack(s)", GUILayout.Height(30f)))
                {
                    try
                    {
                        List<EncryptedFunscriptPack> created = ImportExternalFolderToPacks(
                            _externalSourceFolder,
                            _unityOutputFolder,
                            _recursiveScan,
                            out int totalAxesImported);
                        _statusMessage = $"Imported {created.Count} pack(s) ({totalAxesImported} total axes) into '{_unityOutputFolder}'.";
                        if (created.Count > 0)
                        {
                            Selection.activeObject = created[0];
                            EditorGUIUtility.PingObject(created[0]);
                        }
                    }
                    catch (Exception ex)
                    {
                        _statusMessage = $"Import failed: {ex.Message}";
                        Debug.LogError($"[MfpBridge] Funscript import failed: {ex}");
                    }
                }
            }

            EditorGUILayout.Space(12f);
            EditorGUILayout.LabelField("Communication Test Utility (No .funscript Required)", EditorStyles.boldLabel);
            _dummyPeriodSec = EditorGUILayout.Slider("Sine Period (sec)", _dummyPeriodSec, 0.5f, 10.0f);
            _dummySampleRateHz = EditorGUILayout.IntSlider("Sample Rate (Hz)", _dummySampleRateHz, 15, 60);

            if (GUILayout.Button("Generate Dummy Sine-Wave Pack (L0..R2)", GUILayout.Height(28f)))
            {
                string folder = string.IsNullOrWhiteSpace(_unityOutputFolder) ? DefaultOutputAssetFolder : _unityOutputFolder.TrimEnd('/');
                string assetPath = $"{folder}/Dummy_Sine{_dummyPeriodSec:0.#}s_Pack.asset";
                EncryptedFunscriptPack pack = GenerateDummySinePackAsset(assetPath, _dummyPeriodSec, _dummySampleRateHz);
                if (pack != null)
                {
                    _statusMessage = $"Created dummy 6-axis sine pack at '{assetPath}' ({pack.DurationSec:F2}s, {pack.AxisEntryCount} axes).";
                    Selection.activeObject = pack;
                    EditorGUIUtility.PingObject(pack);
                }
            }

            EditorGUILayout.Space(10f);
            EditorGUILayout.HelpBox(_statusMessage, MessageType.None);
        }

        /// <summary>
        /// Scans an external folder for multi-axis .funscript files, groups them by base clip name,
        /// encrypts all axes into EncryptedFunscriptPack assets, and saves them under unityOutputFolder.
        /// </summary>
        public static List<EncryptedFunscriptPack> ImportExternalFolderToPacks(
            string externalFolderPath,
            string unityOutputFolder,
            bool recursive,
            out int totalAxesImported)
        {
            totalAxesImported = 0;
            var results = new List<EncryptedFunscriptPack>();

            if (string.IsNullOrWhiteSpace(externalFolderPath) || !Directory.Exists(externalFolderPath))
                throw new DirectoryNotFoundException($"External funscript folder not found: '{externalFolderPath}'");

            string cleanOutFolder = string.IsNullOrWhiteSpace(unityOutputFolder)
                ? DefaultOutputAssetFolder
                : unityOutputFolder.Replace('\\', '/').TrimEnd('/');
            EnsureUnityAssetFolderExists(cleanOutFolder);

            SearchOption opt = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            string[] files = Directory.GetFiles(externalFolderPath, "*.funscript", opt);

            // Group files by normalized base clip name (supporting multi-axis files like clip.funscript + clip.pitch.funscript)
            var grouped = new Dictionary<string, Dictionary<MfpAxis, string>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                string filePath = files[i];
                if (!MfpAxisUtility.TryParseAxisFromFileName(filePath, out MfpAxis axis, out string baseName))
                    continue;

                string json = File.ReadAllText(filePath, Encoding.UTF8);
                if (!grouped.TryGetValue(baseName, out Dictionary<MfpAxis, string> axisMap))
                {
                    axisMap = new Dictionary<MfpAxis, string>(MfpAxisUtility.AxisCount);
                    grouped[baseName] = axisMap;
                }
                axisMap[axis] = json;
            }

            foreach (var kv in grouped)
            {
                string safeStem = MfpAxisUtility.SanitizeMediaStem(kv.Key);
                string assetPath = $"{cleanOutFolder}/{safeStem}_FunscriptPack.asset";

                EncryptedFunscriptPack pack = AssetDatabase.LoadAssetAtPath<EncryptedFunscriptPack>(assetPath);
                if (pack == null)
                {
                    pack = ScriptableObject.CreateInstance<EncryptedFunscriptPack>();
                    pack.SetEncryptedAxes(safeStem, kv.Value);
                    AssetDatabase.CreateAsset(pack, assetPath);
                }
                else
                {
                    pack.SetEncryptedAxes(safeStem, kv.Value);
                    EditorUtility.SetDirty(pack);
                }

                totalAxesImported += pack.AxisEntryCount;
                results.Add(pack);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return results;
        }

        /// <summary>
        /// Imports matching multi-axis .funscript files from an external folder directly into an existing pack asset.
        /// If multiple clip groups exist in the folder, uses the first group (or the group matching pack.MediaId).
        /// </summary>
        public static int ImportExternalFolderIntoExistingPack(EncryptedFunscriptPack targetPack, string externalFolderPath)
        {
            if (targetPack == null)
                throw new ArgumentNullException(nameof(targetPack));
            if (string.IsNullOrWhiteSpace(externalFolderPath) || !Directory.Exists(externalFolderPath))
                throw new DirectoryNotFoundException($"External folder not found: '{externalFolderPath}'");

            string[] files = Directory.GetFiles(externalFolderPath, "*.funscript", SearchOption.TopDirectoryOnly);
            var grouped = new Dictionary<string, Dictionary<MfpAxis, string>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                if (!MfpAxisUtility.TryParseAxisFromFileName(files[i], out MfpAxis axis, out string baseName))
                    continue;
                if (!grouped.TryGetValue(baseName, out Dictionary<MfpAxis, string> axisMap))
                {
                    axisMap = new Dictionary<MfpAxis, string>(MfpAxisUtility.AxisCount);
                    grouped[baseName] = axisMap;
                }
                axisMap[axis] = File.ReadAllText(files[i], Encoding.UTF8);
            }

            if (grouped.Count == 0)
                return 0;

            string chosenStem = null;
            Dictionary<MfpAxis, string> chosenMap = null;
            foreach (var kv in grouped)
            {
                if (chosenStem == null || string.Equals(MfpAxisUtility.SanitizeMediaStem(kv.Key), targetPack.MediaId, StringComparison.OrdinalIgnoreCase))
                {
                    chosenStem = kv.Key;
                    chosenMap = kv.Value;
                }
            }

            Undo.RecordObject(targetPack, "Import Encrypted Funscript Pack");
            targetPack.SetEncryptedAxes(chosenStem, chosenMap);
            EditorUtility.SetDirty(targetPack);
            AssetDatabase.SaveAssets();
            return targetPack.AxisEntryCount;
        }

        /// <summary>
        /// Creates or overwrites a dummy periodic sine-wave EncryptedFunscriptPack (all 6 axes L0..R2)
        /// purely in memory so communication can be verified before real .funscript files exist.
        /// </summary>
        public static EncryptedFunscriptPack GenerateDummySinePackAsset(
            string unityAssetPath,
            float periodSec = 2.0f,
            int sampleRateHz = 30)
        {
            string normalizedPath = unityAssetPath.Replace('\\', '/');
            string dir = Path.GetDirectoryName(normalizedPath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(dir))
                EnsureUnityAssetFolderExists(dir);

            EncryptedFunscriptPack pack = AssetDatabase.LoadAssetAtPath<EncryptedFunscriptPack>(normalizedPath);
            if (pack == null)
            {
                pack = ScriptableObject.CreateInstance<EncryptedFunscriptPack>();
                pack.PopulateWithDummySineWave(periodSec, sampleRateHz);
                AssetDatabase.CreateAsset(pack, normalizedPath);
            }
            else
            {
                pack.PopulateWithDummySineWave(periodSec, sampleRateHz);
                EditorUtility.SetDirty(pack);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return pack;
        }

        private static void EnsureUnityAssetFolderExists(string assetFolder)
        {
            if (AssetDatabase.IsValidFolder(assetFolder))
                return;

            string[] parts = assetFolder.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    }

    [CustomEditor(typeof(EncryptedFunscriptPack))]
    public class EncryptedFunscriptPackInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var pack = (EncryptedFunscriptPack)target;
            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("Pack Utilities (In-Memory / External Import)", EditorStyles.boldLabel);

            if (GUILayout.Button("Import External .funscript Folder into This Pack...", GUILayout.Height(26f)))
            {
                string folder = EditorUtility.OpenFolderPanel("Select External Folder with .funscript Files", string.Empty, string.Empty);
                if (!string.IsNullOrEmpty(folder))
                {
                    int axes = EncryptedFunscriptPackEditorWindow.ImportExternalFolderIntoExistingPack(pack, folder);
                    Debug.Log($"[MfpBridge] Imported {axes} axis script(s) into '{pack.name}' from '{folder}'.");
                }
            }

            if (GUILayout.Button("Populate with Dummy 2.0s Sine-Wave (L0..R2)", GUILayout.Height(24f)))
            {
                Undo.RecordObject(pack, "Populate Dummy 2s Sine-Wave");
                pack.PopulateWithDummySineWave(periodSec: 2.0f, sampleRateHz: 30);
                EditorUtility.SetDirty(pack);
                AssetDatabase.SaveAssets();
                Debug.Log($"[MfpBridge] Populated '{pack.name}' with dummy 2.0s 6-axis sine wave.");
            }

            if (GUILayout.Button("Verify In-Memory Decryption (Self-Test)", GUILayout.Height(24f)))
            {
                var map = pack.DecryptAllAxesToMemory();
                var sb = new StringBuilder();
                foreach (var kv in map)
                    sb.Append($"{kv.Key}({kv.Value.Length} chars) ");
                Debug.Log($"[MfpBridge] Decryption self-test OK for '{pack.name}': {map.Count}/{pack.AxisEntryCount} axes -> {sb}");
            }
        }
    }
}
#endif
