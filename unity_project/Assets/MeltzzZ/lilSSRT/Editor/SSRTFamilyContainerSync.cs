using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace lilToon
{
    // lilToon opens .lilcontainer files directly during avatar builds as well as during
    // import. Keep native containers and their stable GUIDs for both shader families.
    // Edit the drawing layout in RTAO; GTAO's folder supplies its own macros and name.
    internal sealed class SSRTFamilyContainerSync : AssetPostprocessor
    {
        private const string SourceFolderGuid = "830bec3a65034621b32a632220fff678";
        private const string GeneratedFolderGuid = "c947c7bb67574778828c1477ab9c30f1";
        private const string Extension = ".lilcontainer";

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted,
            string[] moved, string[] movedFrom, bool didDomainReload)
        {
            string source = AssetDatabase.GUIDToAssetPath(SourceFolderGuid);
            string generated = AssetDatabase.GUIDToAssetPath(GeneratedFolderGuid);
            if(!Directory.Exists(source) || !Directory.Exists(generated)) return;

            bool InFolder(string path, string folder) =>
                path.StartsWith(folder + "/", StringComparison.Ordinal) &&
                path.EndsWith(Extension, StringComparison.Ordinal) &&
                path.LastIndexOf('/') == folder.Length;

            // A renamed layout keeps both families' material references.
            for(int i = 0; i < moved.Length; i++)
            {
                if(!InFolder(movedFrom[i], source) || !InFolder(moved[i], source)) continue;
                var before = generated + "/" + Path.GetFileName(movedFrom[i]);
                var after = generated + "/" + Path.GetFileName(moved[i]);
                if(File.Exists(before) && !File.Exists(after))
                {
                    string error = AssetDatabase.MoveAsset(before, after);
                    if(!string.IsNullOrEmpty(error)) Debug.LogError(error);
                }
            }

            IEnumerable<string> paths = didDomainReload || imported.Contains(source) || imported.Contains(generated)
                ? Directory.EnumerateFiles(source, "*" + Extension).Select(p => p.Replace('\\', '/'))
                : imported.Concat(moved).Concat(deleted.Where(p => InFolder(p, generated)));
            foreach(string name in paths.Where(p => InFolder(p, source) || InFolder(p, generated))
                         .Select(Path.GetFileName).Distinct().ToArray())
            {
                string original = source + "/" + name;
                string target = generated + "/" + name;
                if(!File.Exists(original)) continue;
                byte[] bytes = File.ReadAllBytes(original);
                if(File.Exists(target) && File.ReadAllBytes(target).SequenceEqual(bytes)) continue;
                File.WriteAllBytes(target, bytes);
                AssetDatabase.ImportAsset(target);
            }

            ReimportUsers(imported, source, generated);
        }

        // lilToon records a container's dependency on a shared block ("../X.lilblock") by that relative path,
        // which Unity does not track: an edited or updated block left the containers compiled from the old one.
        private static void ReimportUsers(string[] imported, string source, string generated)
        {
            string shared = Path.GetDirectoryName(source)?.Replace('\\', '/');
            if(string.IsNullOrEmpty(shared)) return;
            var blocks = imported.Where(p => p.EndsWith(".lilblock", StringComparison.Ordinal) &&
                                             p.LastIndexOf('/') == shared.Length &&
                                             p.StartsWith(shared + "/", StringComparison.Ordinal))
                .Select(p => "\"../" + Path.GetFileName(p) + "\"").ToArray();
            if(blocks.Length == 0) return;
            var users = new[] { source, generated }
                .SelectMany(folder => Directory.EnumerateFiles(folder, "*" + Extension))
                .Select(p => p.Replace('\\', '/'))
                .Where(p => { string text = File.ReadAllText(p); return blocks.Any(text.Contains); })
                .ToArray();
            foreach(string path in users) AssetDatabase.ImportAsset(path);
        }
    }
}
