Shader "VRGame/URP/PlugMosaicOverlay"
{
    Properties
    {
        _CellWorldMeters ("Mosaic Cell Size (Meters)", Range(0.003, 0.030)) = 0.011
        _MinCellPixels ("Min Cell Size (Pixels)", Range(2.0, 64.0)) = 8.0
        _MaxCellPixels ("Max Cell Size (Pixels)", Range(8.0, 256.0)) = 64.0
        _OutlineExpandMeters ("Outline Expand (Meters)", Range(0.0, 0.015)) = 0.0022
        _ViewDepthBiasMeters ("View Depth Bias (Meters)", Range(0.0, 0.005)) = 0.0008
        _MosaicOpacity ("Mosaic Opacity", Range(0.0, 1.0)) = 1.0
        [Toggle] _AnchorToObject ("Anchor Grid To Object", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent-50"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "PlugMosaicOverlay"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _CellWorldMeters;
                float _MinCellPixels;
                float _MaxCellPixels;
                float _OutlineExpandMeters;
                float _ViewDepthBiasMeters;
                half _MosaicOpacity;
                float _AnchorToObject;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float4 anchorCS    : TEXCOORD0;
                float  linearDepth : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = SafeNormalize(TransformObjectToWorldNormal(input.normalOS));

                // Slight world-space normal expansion covers the plug silhouette so the outline
                // itself is pixelated, while ZTest LEqual keeps foreground occluders (breasts,
                // hands, clothing) sharp and unpixelated.
                positionWS += normalWS * _OutlineExpandMeters;

                // Small camera-facing bias prevents Z-fighting on grazing angles without poking
                // excessively through tight foreground contact.
                float3 viewDirWS = SafeNormalize(GetWorldSpaceViewDir(positionWS));
                positionWS += viewDirWS * _ViewDepthBiasMeters;

                float4 posCS = TransformWorldToHClip(positionWS);
                output.positionCS = posCS;
                output.linearDepth = max(posCS.w, 0.05);

                // Stable per-object grid anchor reduces stereo grid shimmer in VR.
                float3 anchorWS = TransformObjectToWorld(float3(0.0, 0.0, 0.05));
                output.anchorCS = TransformWorldToHClip(anchorWS);

                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                // URP 17 / RenderGraph-safe screen UV (handles _ScaleBiasRt & VR stereo correctly)
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);

                bool validAnchor = (_AnchorToObject > 0.5) && (input.anchorCS.w > 0.05);
                float refDepth = validAnchor ? input.anchorCS.w : input.linearDepth;
                refDepth = max(refDepth, 0.08);

                float2 scaledScreen = GetScaledScreenParams().xy;
                float projY = max(abs(UNITY_MATRIX_P._m11), 0.1);
                float uvCellY = (_CellWorldMeters * projY) / (2.0 * refDepth);
                float cellPx = clamp(uvCellY * scaledScreen.y, _MinCellPixels, _MaxCellPixels);

                float2 uvCell = float2(
                    cellPx / max(scaledScreen.x, 1.0),
                    cellPx / max(scaledScreen.y, 1.0));
                uvCell = max(uvCell, float2(1e-4, 1e-4));

                float2 originUV = float2(0.0, 0.0);
                if (validAnchor)
                {
                    float2 ndc = input.anchorCS.xy / max(input.anchorCS.w, 1e-4);
                    #if UNITY_UV_STARTS_AT_TOP
                        originUV = float2(ndc.x * 0.5 + 0.5, 0.5 - ndc.y * 0.5);
                    #else
                        originUV = ndc * 0.5 + 0.5;
                    #endif
                    TransformNormalizedScreenUV(originUV);
                }

                float2 cellIdx = floor((screenUV - originUV) / uvCell);
                float2 cellOrigin = originUV + cellIdx * uvCell;

                // 2x2 box average within the exact quantized cell produces crisp uniform mosaic
                // squares while eliminating single-tap temporal flicker in VR head motion.
                float2 uvMin = float2(0.001, 0.001);
                float2 uvMax = float2(0.999, 0.999);
                float3 c00 = SampleSceneColor(clamp(cellOrigin + uvCell * float2(0.25, 0.25), uvMin, uvMax));
                float3 c10 = SampleSceneColor(clamp(cellOrigin + uvCell * float2(0.75, 0.25), uvMin, uvMax));
                float3 c01 = SampleSceneColor(clamp(cellOrigin + uvCell * float2(0.25, 0.75), uvMin, uvMax));
                float3 c11 = SampleSceneColor(clamp(cellOrigin + uvCell * float2(0.75, 0.75), uvMin, uvMax));
                float3 sceneCol = 0.25 * (c00 + c10 + c01 + c11);
                return half4(sceneCol, _MosaicOpacity);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
