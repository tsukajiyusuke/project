Shader "VRGame/URP/CumMilk"
{
    Properties
    {
        [MainColor] _Color ("Base Color", Color) = (0.97, 0.96, 0.95, 0.90)
        _ShadowColor ("Shadow Tint", Color) = (0.86, 0.80, 0.84, 1.0)
        _MatCapTex ("MatCap Texture", 2D) = "white" {}
        _MatCapColor ("MatCap Tint", Color) = (0.98, 0.92, 0.90, 1.0)
        _MatCapStrength ("MatCap Strength", Range(0, 2)) = 0.72
        _RimColor ("Wet Rim Color", Color) = (1.0, 1.0, 1.0, 1.0)
        _RimPower ("Wet Rim Power", Range(1, 10)) = 4.5
        _RimStrength ("Wet Rim Strength", Range(0, 1.5)) = 0.55
        _RimShadeColor ("Rim Shade Color", Color) = (0.76, 0.70, 0.73, 1.0)
        _RimShadeStrength ("Rim Shade Strength", Range(0, 1)) = 0.25
        _SpecStrength ("Specular Wet Sheen", Range(0, 2)) = 0.65
        _SpecPower ("Specular Shininess", Range(8, 256)) = 72.0

        // Organic spreading appearance (1.5 = fully visible, 0.0 = fully retracted)
        _CumSpread ("Spread Progress", Float) = 1.5
        _CumSpreadSoftness ("Spread Edge Softness", Float) = 0.22

        // Live Plug Capsule Anti-Penetration Wrap & Elastic Viscous Stretch (set via MaterialPropertyBlock)
        // _CumPlugBase: xyz = plug base WS, w = plug length (m)
        // _CumPlugAxis: xyz = unit plug axis WS, w = plug radius (m)
        // _CumPlugPush: x = enable (0/1), y = clearance (m), z = wrap skirt width (m), w = axial stretch (m)
        // _CumPlugOutBias: xyz = preferred outward/front normal WS, w = signed stroke stretch [-1..1]
        _CumPlugBase ("Plug Base (xyz) + Len (w)", Vector) = (0, 0, 0, 0.14)
        _CumPlugAxis ("Plug Axis (xyz) + Rad (w)", Vector) = (0, 0, 1, 0.017)
        _CumPlugPush ("Plug Enable/Clear/Skirt/Stretch", Vector) = (0, 0.003, 0.034, 0.022)
        _CumPlugOutBias ("Plug Outward Bias (xyz) + Stroke (w)", Vector) = (0, 0, 1, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+5"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CumMilkForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_MatCapTex);
            SAMPLER(sampler_MatCapTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float4 _ShadowColor;
                float4 _MatCapColor;
                float  _MatCapStrength;
                float4 _RimColor;
                float  _RimPower;
                float  _RimStrength;
                float4 _RimShadeColor;
                float  _RimShadeStrength;
                float  _SpecStrength;
                float  _SpecPower;
                float  _CumSpread;
                float  _CumSpreadSoftness;
                float4 _CumPlugBase;
                float4 _CumPlugAxis;
                float4 _CumPlugPush;
                float4 _CumPlugOutBias;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                float2 uv2        : TEXCOORD1; // x = normalized radial dist from cluster core [0..1], y = cluster phase seed [0..1]
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                float2 spreadUv   : TEXCOORD3;
                float  stretchFac : TEXCOORD4;
                float  fogFactor  : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 nrmWS = TransformObjectToWorldNormal(IN.normalOS);
                float  stretchFac = 0.0;

                // Real-time GPU Plug Anti-Penetration Wrap & Elastic Viscous Stretch
                // Guaranteed zero-penetration smooth front-wrap over the live plug capsule + skirt tent + axial stroke stretch
                if (_CumPlugPush.x > 0.5)
                {
                    float3 pBase = _CumPlugBase.xyz;
                    float  pLen  = max(0.02, _CumPlugBase.w);
                    float3 pAxis = _CumPlugAxis.xyz;
                    float  aLen  = length(pAxis);
                    pAxis = aLen > 1e-5 ? (pAxis / aLen) : float3(0.0, 0.0, 1.0);
                    float  pRad  = max(0.008, _CumPlugAxis.w);
                    float  clear = max(0.001, _CumPlugPush.y);
                    float  skirt = max(0.012, _CumPlugPush.z);
                    float  axialAmt = _CumPlugPush.w;

                    float3 rel = posWS - pBase;
                    float  tAlong = clamp(dot(rel, pAxis), 0.0, pLen);
                    float3 q = pBase + pAxis * tAlong;
                    float3 radial = posWS - q;
                    float  dist = length(radial);

                    // Stable outward front direction perpendicular to plug axis (wraps liquid OVER the visible side of plug)
                    float3 outBias = _CumPlugOutBias.xyz;
                    float3 outPerp = outBias - pAxis * dot(outBias, pAxis);
                    float  opLen = length(outPerp);
                    if (opLen < 1e-4)
                    {
                        float3 refV = abs(pAxis.y) < 0.9 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
                        outPerp = normalize(cross(pAxis, refV));
                    }
                    else
                    {
                        outPerp /= opLen;
                    }

                    float  minR = pRad + clear;
                    float  h = dot(radial, outPerp);
                    float3 perpOut = radial - outPerp * h;
                    float  s2 = dot(perpOut, perpOut);
                    float  s = sqrt(s2);

                    if (s < minR + skirt && h > -minR - 0.022 && h < minR + skirt)
                    {
                        // Exact front capsule surface height at lateral/cap offset s (exact zero-penetration for all s <= minR)
                        float hCap = sqrt(max(0.0, minR * minR - s2));
                        // 1.0 everywhere inside cylinder (s <= minR), smooth tent skirt drop over [minR, minR + skirt]
                        float sideEnv = 1.0 - smoothstep(minR, minR + skirt, s);
                        // 1.0 everywhere inside plug (h >= -minR), smooth elastic release behind plug over [-minR - 0.020, -minR]
                        float backFade = smoothstep(-minR - 0.020, -minR, h);

                        float prox = (1.0 - smoothstep(0.0, minR + skirt, dist)) * backFade;
                        float wrapLift = max(0.0, hCap - h) * sideEnv * backFade;
                        float skirtLift = (prox * prox) * 0.0025 * sideEnv;
                        float totalLift = wrapLift + skirtLift;
                        posWS += outPerp * totalLift;

                        // Elastic viscous stretching along plug stroke (clamped safe near caps so tip never pierces)
                        float strokeBias = clamp(_CumPlugOutBias.w, -1.0, 1.0);
                        float shaftMask = smoothstep(0.0, 0.015, tAlong) * (1.0 - smoothstep(pLen - 0.015, pLen, tAlong));
                        float tipMask = smoothstep(pLen - 0.024, pLen, tAlong);
                        float axialShift = prox * (shaftMask * axialAmt * strokeBias + tipMask * max(0.0, axialAmt * strokeBias + 0.006));
                        posWS += pAxis * axialShift;

                        // Blend shading normal toward curved front capsule normal so wet specular follows stretched film
                        float3 wrapNrm = normalize(perpOut + outPerp * max(0.004, hCap));
                        float nBlend = saturate((wrapLift > 1e-5 ? 0.80 : prox * 0.55) * sideEnv * backFade);
                        nrmWS = normalize(lerp(nrmWS, wrapNrm, nBlend));
                        stretchFac = saturate(max(prox, (wrapLift / max(0.005, minR)) * 0.85));
                    }
                }

                OUT.positionWS = posWS;
                OUT.normalWS = nrmWS;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.uv = IN.uv;
                OUT.spreadUv = IN.uv2;
                OUT.stretchFac = stretchFac;
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 Frag(Varyings IN, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 N = normalize(IN.normalWS);
                if (!isFrontFace) N = -N;
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                // Organic radial spreading reveal mask (smooth wet edge, zero sudden pop!)
                float spreadProg = _CumSpread;
                float soft = max(0.04, _CumSpreadSoftness);
                float wobble = 0.055 * sin(IN.uv.x * 19.0 + IN.spreadUv.y * 6.2831)
                             + 0.045 * cos(IN.uv.y * 23.0 - IN.spreadUv.y * 9.4247);
                float rDist = saturate(IN.spreadUv.x + wobble);
                float spreadMask = smoothstep(rDist - soft, rDist + 0.02, spreadProg);
                if (spreadMask <= 0.003)
                    discard;

                // Main directional light + ambient illumination
                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 lightCol = mainLight.color;
                float3 ambient = SampleSH(N) * 0.55;

                // Soft half-Lambert milky diffuse wrap
                float ndl = dot(N, L) * 0.5 + 0.5;
                float shadeT = smoothstep(0.18, 0.78, ndl);
                float3 baseCol = lerp(_Color.rgb * _ShadowColor.rgb, _Color.rgb, shadeT);
                float3 litCol = baseCol * (lightCol * 0.78 + ambient + 0.28);

                // View-space spherical MatCap gloss (uses GPZ_Milk_MatCap.png)
                float3 nVS = normalize(mul((float3x3)UNITY_MATRIX_V, N));
                float2 matCapUV = nVS.xy * 0.48 + 0.5;
                float3 matCapSample = SAMPLE_TEXTURE2D(_MatCapTex, sampler_MatCapTex, matCapUV).rgb;
                litCol += matCapSample * _MatCapColor.rgb * _MatCapStrength * 0.42;

                // Fresnel wet specular rim & subtle inner rim shade
                float ndv = saturate(dot(N, V));
                float fresnel = pow(1.0 - ndv, _RimPower);
                float rimShade = smoothstep(0.20, 0.75, 1.0 - ndv) * _RimShadeStrength;
                litCol = lerp(litCol, litCol * _RimShadeColor.rgb, rimShade);
                litCol += _RimColor.rgb * fresnel * _RimStrength;

                // Crisp wet specular highlight
                float3 H = normalize(L + V);
                float spec = pow(saturate(dot(N, H)), _SpecPower) * _SpecStrength;
                litCol += lightCol * spec;

                // Subtle extra glossy sheen where liquid is stretched tightly over the plug
                litCol += float3(0.06, 0.06, 0.07) * IN.stretchFac * (0.4 + fresnel);

                float alpha = saturate(_Color.a * spreadMask);
                // Slightly soften ultra-thin advancing edge for realistic liquid meniscus
                alpha *= smoothstep(0.0, 0.25, spreadMask);

                litCol = MixFog(litCol, IN.fogFactor);
                return half4(litCol, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
