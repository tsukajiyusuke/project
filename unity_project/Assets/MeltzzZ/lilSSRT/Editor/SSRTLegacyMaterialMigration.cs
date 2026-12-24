#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace lilToon
{
    internal static class SSRTLegacyMaterialMigration
    {
        private const string LightingKeyword = "LILSSRT_LIGHTING_ON";

        private static readonly string[] AOAlgorithmKeywords =
        {
            "LILSSRT_AO_SSRTAO",
            "LILSSRT_AO_XEGTAO",
            "LILSSRT_AO_FAST_SSRTAO",
            "LILSSRT_AO_FAST_XEGTAO"
        };

        private static bool didMigrateAll;

        public static void MigrateAllOnce()
        {
            if(didMigrateAll) return;
            didMigrateAll = true;

            foreach(string guid in AssetDatabase.FindAssets("t:Material"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if(!SSRTShaderFamily.MayUseLilSSRTShader(path)) continue;

                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if(Migrate(material)) EditorUtility.SetDirty(material);
            }
        }

        public static bool Migrate(Material material)
        {
            if(!SSRTShaderFamily.IsLilSSRTMaterial(material) || !HasLegacyKeyword(material)) return false;

            bool changed = false;
            int legacyAlgorithm = GetLegacyAlgorithm(material);
            if(material.HasProperty("_LilSSRTAO"))
            {
                float aoEnabled = legacyAlgorithm >= 0 ? 1.0f : 0.0f;
                if(!Mathf.Approximately(material.GetFloat("_LilSSRTAO"), aoEnabled))
                {
                    material.SetFloat("_LilSSRTAO", aoEnabled);
                    changed = true;
                }
            }

            if(legacyAlgorithm >= 0
                && material.HasProperty("_LilSSRTAOAlgorithm")
                && !Mathf.Approximately(material.GetFloat("_LilSSRTAOAlgorithm"), legacyAlgorithm))
            {
                material.SetFloat("_LilSSRTAOAlgorithm", legacyAlgorithm);
                changed = true;
            }

            if(material.IsKeywordEnabled(LightingKeyword)
                && material.HasProperty("_FakeBounceLight")
                && !SSRTToggleUtility.IsEnabled(material, "_FakeBounceLight"))
            {
                material.SetFloat("_FakeBounceLight", 1.0f);
                changed = true;
            }

            changed |= RemoveLegacyKeywords(material);
            changed |= SSRTShaderFamily.ApplyToMaterial(material, false);
            return changed;
        }

        private static bool HasLegacyKeyword(Material material)
        {
            if(material == null) return false;
            for(int i = 0; i < AOAlgorithmKeywords.Length; i++)
            {
                if(material.IsKeywordEnabled(AOAlgorithmKeywords[i])) return true;
            }
            return material.IsKeywordEnabled(LightingKeyword);
        }

        private static int GetLegacyAlgorithm(Material material)
        {
            for(int i = 0; i < AOAlgorithmKeywords.Length; i++)
            {
                if(material.IsKeywordEnabled(AOAlgorithmKeywords[i])) return i >= 2 ? i - 2 : i;
            }
            return -1;
        }

        private static bool RemoveLegacyKeywords(Material material)
        {
            bool changed = false;
            for(int i = 0; i < AOAlgorithmKeywords.Length; i++)
            {
                changed |= DisableKeyword(material, AOAlgorithmKeywords[i]);
            }
            changed |= DisableKeyword(material, LightingKeyword);
            return changed;
        }

        private static bool DisableKeyword(Material material, string keyword)
        {
            if(!material.IsKeywordEnabled(keyword)) return false;
            material.DisableKeyword(keyword);
            return true;
        }
    }
}
#endif
