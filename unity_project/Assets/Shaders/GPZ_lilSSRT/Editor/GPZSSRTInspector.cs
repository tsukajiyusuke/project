#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace lilToon
{
    public class GPZSSRTInspector : lilToonInspector
    {
        private const string ShaderNamePrefix = "GPZ_lilSSRT";

        private static readonly (string label, string[] names)[] GpzGroups =
        {
            ("GPZ Dent", new[]
            {
                "_GPZ_DentEnable", "_GPZ_DentRadius", "_GPZ_DentDepth", "_GPZ_DentShape", "_GPZ_DentInside", "_GPZ_DentSink",
                "_GPZ_DentNormal", "_GPZ_DentNormalEps", "_GPZ_Segment", "_GPZ_Mask", "_GPZ_BlushColor", "_GPZ_BlushCurve",
            }),
            ("GPZ Touch", new[]
            {
                "_GPZ_TouchEnable", "_GPZ_TouchDepth", "_GPZ_TouchRadius",
                "_GPZ_TouchNormalEps", "_GPZ_TouchRange", "_GPZ_TouchMask",
            }),
            ("GPZ Shadow / Occ", new[] { "_GPZ_OccEnable", "_GPZ_OccApply", "_GPZ_OccColor", "_GPZ_OccTraceSat", "_GPZ_OccTraceValue", "_GPZ_OccFade", "_GPZ_OccSmooth", "_GPZ_OccSlopeBias" }),
            ("GPZ Squish", new[]
            {
                "_GPZ_SquishEnable", "_GPZ_SquishStrength", "_GPZ_SquishMax", "_GPZ_SquishFalloff", "_GPZ_SquishSpread", "_GPZ_SquishBias",
                "_GPZ_SquishLayer", "_GPZ_SquishShade", "_GPZ_SquishMode", "_GPZ_SquishShadeColor",
            }),
            ("GPZ Runtime", new[] { "_GPZ_DentOn", "_GPZ_TipN", "_GPZ_Reach", "_GPZ_Origin", "_GPZ_Axis", "_GPZ_DentFadeIn", "_GPZ_AvatarScale", "_GPZ_BaseScale", "_GPZ_SizeScale" }),
        };

        private static readonly string[] SsrtAoProps =
        {
            "_LilSSRTAO", "_LilSSRTAOAlgorithm", "_LilSSRTAOQuality",
            "_LilSSRTAOStrength", "_LilSSRTAOContrast", "_LilSSRTAORadius",
            "_LilSSRTAOUseBandColors", "_LilSSRTAOSingleColor", "_LilSSRTAOColor",
            "_LilSSRTAONearRadius", "_LilSSRTAONearStrength",
            "_LilSSRTAOSecondaryRadius", "_LilSSRTAOSecondaryStrength", "_LilSSRTAOSecondaryColor",
            "_LilSSRTAOTertiaryRadius", "_LilSSRTAOTertiaryStrength", "_LilSSRTAOTertiaryColor",
            "_LilSSRTAODenoise", "_LilSSRTAOSampleJitter",
            "_LilSSRTAOMask", "_LilSSRTAOInvertMask", "_LilSSRTAOMaskStrength",
            "_LilSSRTAODebugMode",
        };

        private static readonly string[] SsrtBounceProps =
        {
            "_FakeBounceLight", "_FakeBouncePreventBlowout", "_FakeBounceBlendMode",
            "_FakeBounceStrength", "_FakeBounceBlur", "_FakeBouncePower", "_FakeBounceNormalBlend",
            "_FakeBounceColor",
            "_FakeBounceMask", "_FakeBounceInvertMask", "_FakeBounceMaskStrength",
            "_FakeBounceTexDown", "_FakeBounceTexRight", "_FakeBounceTexLeft", "_FakeBounceTexFront", "_FakeBounceTexBack",
        };

        private static bool isShowGpz;
        private static bool isShowSsrtAo = true;
        private static bool isShowSsrtBounce = true;
        private static readonly Dictionary<string, bool> isShowGpzGroup = new Dictionary<string, bool>();
        private readonly Dictionary<string, MaterialProperty> propMap = new Dictionary<string, MaterialProperty>();

        public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] props)
        {
            EditorGUI.BeginChangeCheck();
            base.OnGUI(materialEditor, props);
            if (EditorGUI.EndChangeCheck())
            {
                foreach (var obj in materialEditor.targets)
                {
                    if (obj is Material mat) SyncSsrtKeywords(mat);
                }
            }
        }

        public static void SyncSsrtKeywords(Material mat)
        {
            if (mat == null) return;
            bool aoOn = mat.HasProperty("_LilSSRTAO") && Mathf.RoundToInt(mat.GetFloat("_LilSSRTAO")) != 0;
            bool hasAoMask = mat.HasProperty("_LilSSRTAOMask") && mat.GetTexture("_LilSSRTAOMask") != null;
            bool bounceOn = mat.HasProperty("_FakeBounceLight") && Mathf.RoundToInt(mat.GetFloat("_FakeBounceLight")) != 0;
            bool debugOn = mat.HasProperty("_LilSSRTAODebugMode") && Mathf.RoundToInt(mat.GetFloat("_LilSSRTAODebugMode")) != 0;
            int alg = mat.HasProperty("_LilSSRTAOAlgorithm") ? Mathf.RoundToInt(mat.GetFloat("_LilSSRTAOAlgorithm")) : 0;

            SetKw(mat, "LILSSRT_EVAL_VERTEX", false);
            SetKw(mat, "LILSSRT_DYN_VERTEX_ONLY", false);
            SetKw(mat, "LILSSRT_DYN_ADAPTIVE_ONLY", false);
            SetKw(mat, "LILSSRT_DYN_RTAO_ONLY", aoOn && alg == 0);
            SetKw(mat, "LILSSRT_DYN_GTAO_ONLY", aoOn && alg == 1);
            SetKw(mat, "LILSSRT_DYN_PATCH_ONLY", aoOn && alg == 5);
            SetKw(mat, "LILSSRT_AO_MASK", aoOn && hasAoMask);
            SetKw(mat, "LILSSRT_FAKE_BOUNCE", bounceOn);
            SetKw(mat, "LILSSRT_AO_DEBUG", debugOn);
        }

        private static void SetKw(Material mat, string kw, bool enabled)
        {
            if (enabled) mat.EnableKeyword(kw);
            else mat.DisableKeyword(kw);
        }

        protected override void LoadCustomProperties(MaterialProperty[] props, Material material)
        {
            isCustomShader = true;
            ReplaceToCustomShaders();
            isShowRenderMode = material != null && material.shader != null && !material.shader.name.Contains("Optional");
            propMap.Clear();

            foreach (var (_, names) in GpzGroups)
                CacheProps(props, names);
            CacheProps(props, SsrtAoProps);
            CacheProps(props, SsrtBounceProps);
        }

        private void CacheProps(MaterialProperty[] props, string[] names)
        {
            foreach (var n in names)
            {
                var p = FindProperty(n, props, false);
                if (p != null) propMap[n] = p;
            }
        }

        protected override void DrawCustomProperties(Material material)
        {
            isShowSsrtAo = Foldout("lilSSRT AO (GPZ Integrated)", "lilSSRT AO", isShowSsrtAo);
            if (isShowSsrtAo)
            {
                EditorGUILayout.BeginVertical(boxOuter);
                DrawPropList(SsrtAoProps);
                EditorGUILayout.EndVertical();
            }

            isShowSsrtBounce = Foldout("lilSSRT Fake Bounce Light", "Fake Bounce", isShowSsrtBounce);
            if (isShowSsrtBounce)
            {
                EditorGUILayout.BeginVertical(boxOuter);
                DrawPropList(SsrtBounceProps);
                EditorGUILayout.EndVertical();
            }

            isShowGpz = Foldout("GPZ Settings", "GPZ", isShowGpz);
            if (isShowGpz)
            {
                EditorGUILayout.BeginVertical(boxOuter);
                foreach (var (label, names) in GpzGroups)
                {
                    isShowGpzGroup.TryGetValue(label, out var open);
                    open = EditorGUILayout.Foldout(open, label, true);
                    isShowGpzGroup[label] = open;
                    if (!open) continue;
                    EditorGUILayout.BeginVertical(boxInnerHalf);
                    DrawPropList(names);
                    EditorGUILayout.EndVertical();
                }
                EditorGUILayout.EndVertical();
            }
        }

        private void DrawPropList(string[] names)
        {
            foreach (var n in names)
            {
                if (propMap.TryGetValue(n, out var p))
                    m_MaterialEditor.ShaderProperty(p, p.displayName);
            }
        }

        protected override void ReplaceToCustomShaders()
        {
            lts = Shader.Find(ShaderNamePrefix + "/lilToon");
            ltso = Shader.Find("Hidden/" + ShaderNamePrefix + "/OpaqueOutline");
        }
    }
}
#endif
