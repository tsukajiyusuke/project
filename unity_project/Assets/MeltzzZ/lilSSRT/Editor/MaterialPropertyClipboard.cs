#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace lilToon
{
    /// <summary>
    /// Stores material property values independently from the inspector UI that owns them.
    /// </summary>
    internal sealed class MaterialPropertyClipboard
    {
        private readonly Dictionary<string, PropertyValue> values = new Dictionary<string, PropertyValue>();

        public void CopyFrom(MaterialProperty[] properties)
        {
            values.Clear();
            foreach(MaterialProperty property in properties)
            {
                if(property == null) continue;
                values[property.name] = PropertyValue.From(property);
            }
        }

        public void PasteTo(MaterialProperty[] properties, bool includeTextures)
        {
            foreach(MaterialProperty property in properties)
            {
                if(property == null || !values.TryGetValue(property.name, out PropertyValue value)) continue;
                value.ApplyTo(property, includeTextures);
            }
        }

        private struct PropertyValue
        {
            private float floatValue;
            private Color colorValue;
            private Vector4 vectorValue;
            private Texture textureValue;

            public static PropertyValue From(MaterialProperty property)
            {
                return new PropertyValue
                {
                    floatValue = property.floatValue,
                    colorValue = property.colorValue,
                    vectorValue = property.vectorValue,
                    textureValue = property.textureValue
                };
            }

            public void ApplyTo(MaterialProperty property, bool includeTextures)
            {
                switch(property.type)
                {
                    case MaterialProperty.PropType.Color:
                        property.colorValue = colorValue;
                        break;
                    case MaterialProperty.PropType.Vector:
                        property.vectorValue = vectorValue;
                        break;
                    case MaterialProperty.PropType.Float:
                    case MaterialProperty.PropType.Range:
#if UNITY_2021_1_OR_NEWER
                    case MaterialProperty.PropType.Int:
#endif
                        property.floatValue = floatValue;
                        break;
                    case MaterialProperty.PropType.Texture:
                        if(includeTextures) property.textureValue = textureValue;
                        break;
                }
            }
        }
    }
}
#endif
