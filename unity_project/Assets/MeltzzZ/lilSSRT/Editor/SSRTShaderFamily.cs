#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace lilToon
{
    internal static class SSRTShaderFamily
    {
        private const string ShaderName = "lilSSRT";
        internal const string DenoiseSuffix = "[Optional] Face Denoise";

        private static readonly string[] Families =
        {
            "",
            "RTAO",
            "GTAO"
        };

        private static readonly string[] VisibleSuffixes =
        {
            "lilToon",
            "[Optional] OutlineOnly/Opaque",
            "[Optional] OutlineOnly/Cutout",
            "[Optional] OutlineOnly/Transparent",
            "lilToonLite",
            "[Optional] FurOnly/Transparent",
            "[Optional] FurOnly/Cutout",
            "[Optional] FurOnly/TwoPass",
            "[Optional] FakeShadow",
            "[Optional] Overlay",
            "[Optional] OverlayOnePass",
            "[Optional] LiteOverlay",
            "[Optional] LiteOverlayOnePass",
            "lilToonMulti"
        };

        private static readonly string[] StandardAOTessellationSuffixes =
        {
            "lilToon",
            "Cutout",
            "Transparent",
            "OnePassTransparent",
            "TwoPassTransparent",
            "OpaqueOutline",
            "CutoutOutline",
            "TransparentOutline",
            "OnePassTransparentOutline",
            "TwoPassTransparentOutline"
        };

        private static readonly string[] AOTessellationSuffixes =
        {
            "AOTessellation/Opaque",
            "AOTessellation/Cutout",
            "AOTessellation/Transparent",
            "AOTessellation/OnePassTransparent",
            "AOTessellation/TwoPassTransparent",
            "AOTessellation/OpaqueOutline",
            "AOTessellation/CutoutOutline",
            "AOTessellation/TransparentOutline",
            "AOTessellation/OnePassTransparentOutline",
            "AOTessellation/TwoPassTransparentOutline"
        };

        private static readonly Dictionary<string, Shader> shaderCache = new Dictionary<string, Shader>();
        private static string shadersRoot;

        public static Shader FindShader(int algorithm, string suffix)
        {
            return FindShader(BuildShaderName(algorithm, suffix));
        }

        public static Shader FindShader(string name)
        {
            if(string.IsNullOrEmpty(name)) return null;
            if(shaderCache.TryGetValue(name, out Shader cached)) return cached;

            Shader shader = Shader.Find(name);
            shaderCache[name] = shader;
            return shader;
        }

        // マテリアルをロードせずに lilSSRT シェーダーを使っている可能性を調べる。
        // AssetDatabase.GetDependencies はインポート済みの依存情報を返すだけなので、
        // マテリアル本体も参照先シェーダーもメモリに読み込まれない。
        public static bool MayUseLilSSRTShader(string materialPath)
        {
            string root = GetShadersRoot();
            if(string.IsNullOrEmpty(root)) return true;

            foreach(string dependency in AssetDatabase.GetDependencies(materialPath, false))
            {
                if(dependency.StartsWith(root, System.StringComparison.Ordinal)) return true;
            }
            return false;
        }

        internal static void ClearCaches()
        {
            shaderCache.Clear();
            shadersRoot = null;
        }

        private static string GetShadersRoot()
        {
            if(shadersRoot != null) return shadersRoot;

            Shader shader = FindShader(-1, "lilToon");
            string path = shader == null ? null : AssetDatabase.GetAssetPath(shader);
            string directory = string.IsNullOrEmpty(path) ? null : Path.GetDirectoryName(path);
            shadersRoot = string.IsNullOrEmpty(directory)
                ? string.Empty
                : directory.Replace(Path.DirectorySeparatorChar, '/') + "/";
            return shadersRoot;
        }

        public static void ApplyToTargets(Object[] targets, bool markDirty)
        {
            if(targets == null) return;
            foreach(Object target in targets)
            {
                if(target is Material material) ApplyToMaterial(material, markDirty);
            }
        }

        public static bool ApplyToMaterial(Material material, bool markDirty)
        {
            if(!IsLilSSRTMaterial(material)) return false;

            string suffix = GetShaderSuffix(material.shader.name);
            if(string.IsNullOrEmpty(suffix)) return false;

            if(suffix == DenoiseSuffix) suffix = "lilToon";
            return SwitchShader(material, FindShader(GetMaterialAlgorithm(material), suffix), markDirty);
        }

        public static bool UsesDenoiseCapture(string suffix)
        {
            return suffix == "lilToon" || suffix == "OpaqueOutline" || suffix == "AOTessellation/Opaque" || suffix == "AOTessellation/OpaqueOutline";
        }

        internal static Shader FindStockShader(Material material)
        {
            if(!IsLilSSRTMaterial(material)) return null;

            string suffix = GetShaderSuffix(material.shader.name);
            // AO-only tessellation belongs to lilSSRT. Authored lilToon tessellation
            // has its own Tessellation/... suffix and keeps its original shader type.
            int aoTess = FindAOTessellationSuffixIndex(suffix, false);
            if(aoTess >= 0) suffix = StandardAOTessellationSuffixes[aoTess];
            if(suffix == null || suffix == "lilToon" || suffix == DenoiseSuffix) return FindShader("lilToon");
            if(suffix == "lilToonLite") return FindShader("Hidden/lilToonLite");
            if(suffix == "lilToonMulti") return FindShader("_lil/lilToonMulti");

            const string optional = "[Optional] ";
            bool isOptional = suffix.StartsWith(optional, System.StringComparison.Ordinal);
            if(isOptional) suffix = suffix.Substring(optional.Length);
            string type = suffix.Replace("/", "").Replace("Opaque", "");
            return FindShader((isOptional ? "_lil/[Optional] lilToon" : "Hidden/lilToon") + type);
        }

        internal static void ConvertToStock(Material copy, Shader shader)
        {
            int queue = lilMaterialUtils.GetTrueRenderQueue(copy);
            foreach(string keyword in copy.shaderKeywords)
                if(keyword.StartsWith("LILSSRT_", System.StringComparison.Ordinal))
                    copy.DisableKeyword(keyword);
            // Clear the capture/GrabPass override used on lilSSRT materials.
            copy.SetShaderPassEnabled("Always", true);
            copy.shader = shader;
            copy.renderQueue = queue;
        }

        private static bool SwitchShader(Material material, Shader shader, bool markDirty)
        {
            if(shader == null || material.shader == shader) return false;

            int renderQueue = material.renderQueue;
            material.shader = shader;
            material.renderQueue = renderQueue;
            if(markDirty) EditorUtility.SetDirty(material);
            return true;
        }

        public static bool ApplyAOTessellation(Material material, bool enabled, bool markDirty)
        {
            if(!IsLilSSRTMaterial(material)) return false;

            string suffix = GetShaderSuffix(material.shader.name);
            int mappingIndex = FindAOTessellationSuffixIndex(suffix, enabled);
            if(mappingIndex < 0) return false;

            string desiredSuffix = enabled
                ? AOTessellationSuffixes[mappingIndex]
                : StandardAOTessellationSuffixes[mappingIndex];
            return SwitchShader(material, FindShader(GetMaterialAlgorithm(material), desiredSuffix), markDirty);
        }

        public static bool SupportsAOTessellation(Material material)
        {
            if(!IsLilSSRTMaterial(material)) return false;
            string suffix = GetShaderSuffix(material.shader.name);
            return FindAOTessellationSuffixIndex(suffix, true) >= 0
                || FindAOTessellationSuffixIndex(suffix, false) >= 0;
        }

        public static bool IsAOTessellationMaterial(Material material)
        {
            if(!IsLilSSRTMaterial(material)) return false;
            return FindAOTessellationSuffixIndex(GetShaderSuffix(material.shader.name), false) >= 0;
        }

        public static int GetMaterialAlgorithm(Material material)
        {
            // The RTAO family hosts the shared variant of every algorithm; the GTAO family is no longer used.
            return SSRTToggleUtility.IsEnabled(material, "_LilSSRTAO") ? SSRTMaterialVariants.AlgorithmRTAO : -1;
        }

        public static string BuildShaderName(int algorithm, string suffix)
        {
            string fullName = GetFamilyPrefix(algorithm) + "/" + suffix;
            return IsVisibleSuffix(suffix) ? fullName : "Hidden/" + fullName;
        }

        public static bool IsLilSSRTMaterial(Material material)
        {
            return material != null && material.shader != null && IsLilSSRTShaderName(material.shader.name);
        }

        private static bool IsLilSSRTShaderName(string name)
        {
            return !string.IsNullOrEmpty(name)
                && (name == ShaderName
                    || name.StartsWith(ShaderName + "/")
                    || name.StartsWith("Hidden/" + ShaderName + "/"));
        }

        internal static string GetShaderSuffix(string name)
        {
            if(string.IsNullOrEmpty(name)) return null;

            string normalized = name.StartsWith("Hidden/") ? name.Substring("Hidden/".Length) : name;
            for(int i = Families.Length - 1; i >= 0; i--)
            {
                string prefix = GetFamilyPrefix(i - 1);
                if(normalized == prefix) return null;
                if(normalized.StartsWith(prefix + "/")) return normalized.Substring(prefix.Length + 1);
            }
            return null;
        }

        private static int FindAOTessellationSuffixIndex(string suffix, bool sourceIsStandard)
        {
            string[] source = sourceIsStandard ? StandardAOTessellationSuffixes : AOTessellationSuffixes;
            for(int i = 0; i < source.Length; i++)
            {
                if(suffix == source[i]) return i;
            }
            return -1;
        }

        private static string GetFamilyPrefix(int algorithm)
        {
            return algorithm < 0
                ? ShaderName
                : ShaderName + "/" + Families[Mathf.Clamp(algorithm + 1, 1, Families.Length - 1)];
        }

        private static bool IsVisibleSuffix(string suffix)
        {
            for(int i = 0; i < VisibleSuffixes.Length; i++)
            {
                if(suffix == VisibleSuffixes[i]) return true;
            }
            return false;
        }
    }

    internal sealed class SSRTShaderAssetPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if(ContainsShader(imported) || ContainsShader(deleted) || ContainsShader(moved) || ContainsShader(movedFrom))
            {
                SSRTShaderFamily.ClearCaches();
            }
        }

        private static bool ContainsShader(string[] paths)
        {
            for(int i = 0; i < paths.Length; i++)
            {
                if(paths[i].EndsWith(".shader", System.StringComparison.OrdinalIgnoreCase)
                    || paths[i].EndsWith(".lilcontainer", System.StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
#endif
