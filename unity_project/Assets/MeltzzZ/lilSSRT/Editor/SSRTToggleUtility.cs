#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace lilToon
{
    internal static class SSRTToggleUtility
    {
        public static bool IsEnabled(MaterialProperty property)
        {
            return property != null && Mathf.RoundToInt(property.floatValue) != 0;
        }

        public static bool IsEnabled(Material material, string propertyName)
        {
            return material != null
                && material.HasProperty(propertyName)
                && Mathf.RoundToInt(material.GetFloat(propertyName)) != 0;
        }
    }
}
#endif
