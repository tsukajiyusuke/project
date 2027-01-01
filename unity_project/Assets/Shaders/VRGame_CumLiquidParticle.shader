Shader "VRGame/URP/CumLiquidParticle"
{
    Properties
    {
        [MainColor] _Color ("Base Color", Color) = (0.97, 0.96, 0.95, 0.92)
        _ShadowColor ("Shadow Tint", Color) = (0.85, 0.79, 0.83, 1.0)
        _MatCapTex ("MatCap Texture", 2D) = "white" {}
        _MatCapColor ("MatCap Tint", Color) = (0.99, 0.94, 0.92, 1.0)
        _MatCapStrength ("MatCap Strength", Range(0, 2)) = 0.86
        _RimColor ("Wet Rim Color", Color) = (1.0, 1.0, 1.0, 1.0)
        _RimPower ("Wet Rim Power", Range(1, 10)) = 5.0
        _RimStrength ("Wet Rim Strength", Range(0, 1.5)) = 0.42
        _RimShadeColor ("Rim Shade Color", Color) = (0.86, 0.82, 0.84, 1.0)
        _RimShadeStrength ("Rim Shade Strength", Range(0, 1)) = 0.03
        _SpecStrength ("Specular Wet Sheen", Range(0, 2)) = 0.85
        _SpecPower ("Specular Shininess", Range(8, 256)) = 72.0
        _PinpointSpecStrength ("Wet Pinpoint Specular", Range(0, 2)) = 0.74
        _PinpointSpecPower ("Wet Pinpoint Shininess", Range(32, 512)) = 240.0
        _MeniscusFeather ("Meniscus Base Edge Feather", Range(0.01, 0.75)) = 0.50
        _IsTrailRibbon ("Is Particle Trail Ribbon (0=Mesh, 1=Trail)", Float) = 0.0

        // Live Plug Capsule Anti-Penetration Wrap & Elastic Viscous Stretch (set via MaterialPropertyBlock)
        _CumPlugBase ("Plug Base (xyz) + Len (w)", Vector) = (0, 0, 0, 0.14)
        _CumPlugAxis ("Plug Axis (xyz) + Rad (w)", Vector) = (0, 0, 1, 0.017)
        _CumPlugPush ("Plug Enable/Clear/Skirt/Stretch", Vector) = (0, 0.004, 0.036, 0.022)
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
            Name "CumLiquidParticleForward"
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
                float  _PinpointSpecStrength;
                float  _PinpointSpecPower;
                float  _MeniscusFeather;
                float  _IsTrailRibbon;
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
                half4  color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                half4  color      : COLOR;
                float  stretchFac : TEXCOORD3;
                float  fogFactor  : TEXCOORD4;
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

                // Real-time GPU Plug Anti-Penetration Wrap & Viscous Stretch over live plug capsule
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
                        float hCap = sqrt(max(0.0, minR * minR - s2));
                        float sideEnv = 1.0 - smoothstep(minR, minR + skirt, s);
                        float backFade = smoothstep(-minR - 0.020, -minR, h);

                        float prox = (1.0 - smoothstep(0.0, minR + skirt, dist)) * backFade;
                        float wrapLift = max(0.0, hCap - h) * sideEnv * backFade;
                        float skirtLift = (prox * prox) * 0.0020 * sideEnv;
                        posWS += outPerp * (wrapLift + skirtLift);

                        float strokeBias = clamp(_CumPlugOutBias.w, -1.0, 1.0);
                        float shaftMask = smoothstep(0.0, 0.015, tAlong) * (1.0 - smoothstep(pLen - 0.015, pLen, tAlong));
                        float tipMask = smoothstep(pLen - 0.024, pLen, tAlong);
                        float axialShift = prox * (shaftMask * axialAmt * strokeBias + tipMask * max(0.0, axialAmt * strokeBias + 0.005));
                        posWS += pAxis * axialShift;

                        float3 wrapNrm = normalize(perpOut + outPerp * max(0.004, hCap));
                        float nBlend = saturate((wrapLift > 1e-5 ? 0.72 : prox * 0.45) * sideEnv * backFade);
                        nrmWS = normalize(lerp(nrmWS, wrapNrm, nBlend));
                        stretchFac = saturate(max(prox, (wrapLift / max(0.005, minR)) * 0.80));
                    }
                }

                OUT.positionWS = posWS;
                OUT.normalWS = nrmWS;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                OUT.stretchFac = stretchFac;
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 Frag(Varyings IN, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float3 N = length(IN.normalWS) > 1e-4 ? normalize(IN.normalWS) : V;
                if (!isFrontFace) N = -N;

                float shapeAlpha = 1.0;
                float thickness = 1.0;

                if (_IsTrailRibbon >= 0.5)
                {
                    // Reconstruct 3D rounded cylindrical tube normal across ParticleSystem.Trails ribbon width (uv.y in [0..1])
                    float cross = (IN.uv.y - 0.5) * 2.0;
                    float radialSq = saturate(1.0 - cross * cross);
                    float edgeFade = smoothstep(0.0, 0.30, radialSq);
                    // Gentle organic taper at start/end of trail streak (uv.x in [0..1])
                    float tipFade = smoothstep(0.0, 0.08, IN.uv.x) * smoothstep(0.0, 0.06, 1.0 - IN.uv.x);
                    shapeAlpha = edgeFade * tipFade;
                    thickness = sqrt(radialSq);

                    // Compute exact world-space across-ribbon direction using screen-space derivatives
                    float3 dpDx = ddx(IN.positionWS);
                    float3 dpDy = ddy(IN.positionWS);
                    float  duDx = ddx(IN.uv.y);
                    float  duDy = ddy(IN.uv.y);
                    float3 widthDir = dpDx * duDx + dpDy * duDy;
                    float  wLenSq = dot(widthDir, widthDir);
                    if (wLenSq > 1e-12)
                    {
                        widthDir *= rsqrt(wLenSq);
                    }
                    else
                    {
                        widthDir = normalize(UNITY_MATRIX_I_V._m00_m10_m20);
                    }

                    // Ensure base normal points generally toward viewer so cylindrical bend stays convex
                    float3 baseN = dot(N, V) >= 0.0 ? N : -N;
                    float  tubeZ = sqrt(max(0.08, radialSq));
                    N = normalize(baseN * tubeZ + widthDir * (cross * 0.85));
                }
                else
                {
                    // 3D cohesive viscous puddle lobe or tubular liquid stream:
                    // uv.y encodes normalized crown height [0 = soft meniscus edge .. 1 = glossy apex / solid tube]
                    // Smooth cubic feather lets overlapping puddle lobes fuse seamlessly into ONE cohesive liquid pool!
                    float wobble = 0.022 * sin(IN.uv.x * 12.5663) + 0.015 * cos(IN.uv.x * 18.8495);
                    float h = saturate(IN.uv.y + wobble * (1.0 - IN.uv.y));
                    float feather = max(0.04, _MeniscusFeather);
                    float sA = smoothstep(0.0, feather, h);
                    shapeAlpha = sA * sA * (3.0 - 2.0 * sA);
                    thickness = lerp(0.84, 1.0, smoothstep(0.0, 0.55, h));
                }

                half alpha = saturate(_Color.a * IN.color.a * shapeAlpha * lerp(0.86, 1.0, thickness));
                if (alpha <= 0.004)
                    discard;

                // Main directional light + spherical harmonics ambient
                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 lightCol = mainLight.color;
                float3 ambient = SampleSH(N) * 0.56;

                // Creamy subsurface half-Lambert shading (slightly warmer/richer at thick core, cooler at thin meniscus)
                float ndl = dot(N, L) * 0.5 + 0.5;
                float shadeT = smoothstep(0.16, 0.78, ndl);
                float3 tintCol = _Color.rgb * IN.color.rgb;
                float3 baseCol = lerp(tintCol * _ShadowColor.rgb, tintCol, shadeT);
                float3 litCol = baseCol * (lightCol * 0.78 + ambient + 0.28);

                // View-space spherical MatCap gloss (GPZ_Milk_MatCap.png)
                float3 nVS = normalize(mul((float3x3)UNITY_MATRIX_V, N));
                float2 matCapUV = nVS.xy * 0.48 + 0.5;
                float3 matCapSample = SAMPLE_TEXTURE2D(_MatCapTex, sampler_MatCapTex, matCapUV).rgb;
                litCol += matCapSample * _MatCapColor.rgb * _MatCapStrength * 0.44;

                // Fresnel wet meniscus sheen & inner rim thickness contour
                float ndv = saturate(dot(N, V));
                float fresnel = pow(1.0 - ndv, _RimPower);
                float rimShade = smoothstep(0.22, 0.78, 1.0 - ndv) * _RimShadeStrength;
                litCol = lerp(litCol, litCol * _RimShadeColor.rgb, rimShade);
                litCol += _RimColor.rgb * fresnel * _RimStrength;

                // Dual specular: broad viscous glossy coat + crisp pinpoint wet highlight
                float3 H = normalize(L + V);
                float ndh = saturate(dot(N, H));
                float specBroad = pow(ndh, _SpecPower) * _SpecStrength;
                float specPinpoint = pow(ndh, _PinpointSpecPower) * _PinpointSpecStrength;
                litCol += lightCol * (specBroad + specPinpoint);

                // Extra wet sheen when stretched over the live plug
                litCol += float3(0.06, 0.06, 0.07) * IN.stretchFac * (0.4 + fresnel);

                litCol = MixFog(litCol, IN.fogFactor);
                return half4(litCol, alpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
