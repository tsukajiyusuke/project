#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace lilToon
{
    // 構造は lilToon (MIT) のカスタムシェーダー雛形 TemplateFull に倣う。
    public class GPZInspector : lilToonInspector
    {
        private const string shaderName = "GPZ";
        private const string langGuid = "79cce53d57294e60bd90a50ddf9785dc";

        private static readonly (string group, string[] names)[] Groups =
        {
            ("sGPZDent", new[]
            {
                "_GPZ_DentEnable", "_GPZ_DentRadius", "_GPZ_DentDepth", "_GPZ_DentShape", "_GPZ_DentInside", "_GPZ_DentSink",
                "_GPZ_DentNormal", "_GPZ_DentNormalEps", "_GPZ_Segment", "_GPZ_Mask", "_GPZ_BlushColor", "_GPZ_BlushCurve",
            }),
            ("sGPZTouch", new[]
            {
                "_GPZ_TouchEnable", "_GPZ_TouchDepth", "_GPZ_TouchRadius",
                "_GPZ_TouchNormalEps", "_GPZ_TouchRange", "_GPZ_TouchMask",
            }),
            ("sGPZShadow", new[] { "_GPZ_OccEnable", "_GPZ_OccApply", "_GPZ_OccColor", "_GPZ_OccTraceSat", "_GPZ_OccTraceValue", "_GPZ_OccFade", "_GPZ_OccSmooth", "_GPZ_OccSlopeBias" }),
            ("sGPZSSAO", new[]
            {
                "_GPZ_AOEnable", "_GPZ_AOIntensity", "_GPZ_AORadius", "_GPZ_AOSamples", "_GPZ_AOBias", "_GPZ_AORange",
                "_GPZ_AOCone", "_GPZ_AOJitter", "_GPZ_AOPower", "_GPZ_AOSoft", "_GPZ_AOMode", "_GPZ_AOWide",
            }),
            ("sGPZContact", new[]
            {
                "_GPZ_CSEnable", "_GPZ_CSIntensity", "_GPZ_CSLength", "_GPZ_CSSteps", "_GPZ_CSThickness", "_GPZ_CSReject",
                "_GPZ_CSBias", "_GPZ_CSLightMode", "_GPZ_CSDir", "_GPZ_CSNormalBias", "_GPZ_CSSoft", "_GPZ_CSTipFade",
            }),
            ("sGPZRod", new[]
            {
                "_GPZ_RodEnable", "_GPZ_RodIntensity", "_GPZ_RodAO", "_GPZ_RodRadius", "_GPZ_RodSoft", "_GPZ_RodLength", "_GPZ_RodReach",
            }),
            ("sGPZSquish", new[]
            {
                "_GPZ_SquishEnable", "_GPZ_SquishStrength", "_GPZ_SquishMax", "_GPZ_SquishFalloff", "_GPZ_SquishSpread", "_GPZ_SquishBias", "_GPZ_SquishLayer", "_GPZ_SquishShade", "_GPZ_SquishMode", "_GPZ_SquishGlass", "_GPZ_SquishShadeColor", "_GPZ_SquishUnit",
                "_GPZ_SquishDist", "_GPZ_SquishRay", "_GPZ_SquishLocal", "_GPZ_SquishDistB", "_GPZ_SquishRayB", "_GPZ_SquishLocalB",
                "_GPZ_SquishDistD", "_GPZ_SquishRayD", "_GPZ_SquishLocalD",
                "_GPZ_SquishChestPos", "_GPZ_SquishChestX", "_GPZ_SquishChestZ", "_GPZ_SquishHipPos", "_GPZ_SquishHipX", "_GPZ_SquishHipZ",
            }),
            ("sGPZLight", new[]
            {
                "_GPZ_LightEnable", "_GPZ_LightToon", "_GPZ_LightCast", "_GPZ_LightUnit", "_GPZ_LightDebug",
                "_GPZ_LightPos0", "_GPZ_LightDir0", "_GPZ_LightPrm0", "_GPZ_LightPos1", "_GPZ_LightDir1", "_GPZ_LightPrm1",
                "_GPZ_LightPos2", "_GPZ_LightDir2", "_GPZ_LightPrm2",
            }),
            ("sGPZRuntime", new[] { "_GPZ_DentOn", "_GPZ_TipN", "_GPZ_Reach", "_GPZ_Origin", "_GPZ_Axis", "_GPZ_DentFadeIn", "_GPZ_AvatarScale", "_GPZ_BaseScale", "_GPZ_SizeScale","_GPZ_OccAxisA", "_GPZ_OccAxisB", "_GPZ_OccDebug" }),
        };

        private static bool isShowCustomProperties;
        private static readonly Dictionary<string, bool> isShowGroup = new Dictionary<string, bool>();
        private readonly Dictionary<string, MaterialProperty> props = new Dictionary<string, MaterialProperty>();

        protected override void LoadCustomProperties(MaterialProperty[] props, Material material)
        {
            isCustomShader = true;
            ReplaceToCustomShaders();
            isShowRenderMode = !material.shader.name.Contains("Optional");
            LoadCustomLanguage(langGuid);
            this.props.Clear();
            foreach (var (_, names) in Groups)
                foreach (var n in names)
                {
                    var p = FindProperty(n, props, false);
                    if (p != null) this.props[n] = p;
                }
        }

        protected override void DrawCustomProperties(Material material)
        {
            isShowCustomProperties = Foldout(GetLoc("sGPZSettings"), "GPZ", isShowCustomProperties);
            if (!isShowCustomProperties) return;

            EditorGUILayout.BeginVertical(boxOuter);
            EditorGUILayout.HelpBox(GetLoc("sGPZNote"), MessageType.None);
            foreach (var (group, names) in Groups)
            {
                isShowGroup.TryGetValue(group, out var open);
                open = EditorGUILayout.Foldout(open, GetLoc(group), true);
                isShowGroup[group] = open;
                if (!open) continue;
                EditorGUILayout.BeginVertical(boxInnerHalf);
                foreach (var n in names)
                    if (props.TryGetValue(n, out var p))
                        m_MaterialEditor.ShaderProperty(p, p.displayName);
                EditorGUILayout.EndVertical();
            }

            EditorGUILayout.EndVertical();
        }

        protected override void ReplaceToCustomShaders()
        {
            lts         = Shader.Find(shaderName + "/lilToon");
            ltsc        = Shader.Find("Hidden/" + shaderName + "/Cutout");
            ltst        = Shader.Find("Hidden/" + shaderName + "/Transparent");
            ltsot       = Shader.Find("Hidden/" + shaderName + "/OnePassTransparent");
            ltstt       = Shader.Find("Hidden/" + shaderName + "/TwoPassTransparent");

            ltso        = Shader.Find("Hidden/" + shaderName + "/OpaqueOutline");
            ltsco       = Shader.Find("Hidden/" + shaderName + "/CutoutOutline");
            ltsto       = Shader.Find("Hidden/" + shaderName + "/TransparentOutline");
            ltsoto      = Shader.Find("Hidden/" + shaderName + "/OnePassTransparentOutline");
            ltstto      = Shader.Find("Hidden/" + shaderName + "/TwoPassTransparentOutline");

            ltstess     = Shader.Find("Hidden/" + shaderName + "/Tessellation/Opaque");
            ltstessc    = Shader.Find("Hidden/" + shaderName + "/Tessellation/Cutout");
            ltstesst    = Shader.Find("Hidden/" + shaderName + "/Tessellation/Transparent");

            ltstesso    = Shader.Find("Hidden/" + shaderName + "/Tessellation/OpaqueOutline");
            ltstessco   = Shader.Find("Hidden/" + shaderName + "/Tessellation/CutoutOutline");
            ltstessto   = Shader.Find("Hidden/" + shaderName + "/Tessellation/TransparentOutline");

            ltsref      = Shader.Find("Hidden/" + shaderName + "/Refraction");
            ltsrefb     = Shader.Find("Hidden/" + shaderName + "/RefractionBlur");
        }
    }
}
#endif
