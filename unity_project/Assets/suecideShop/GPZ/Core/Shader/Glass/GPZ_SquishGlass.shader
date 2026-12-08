// GPZ_Squish のすりガラス。
// 後ろの景色を GrabPass で取り、深度テクスチャで「ガラスから後ろの物までの距離」を測って、離れているほど強くボカす。
// ガラスにくっついた所はくっきり、離れた所はぼんやり見える。深度テクスチャが無い時は、全体を同じだけボカす。
// GPZ の深度用ライト（GPZ / GPZ_Shadow の「深度用ライトを同梱する」）があれば、深度テクスチャは出る。
Shader "GPZ Squish/Frosted Glass"
{
    Properties
    {
        _Tint        ("Tint (a = 曇り)", Color) = (0.96, 0.97, 1.0, 0.18)
        _BlurStart   ("Blur Start (m)", Range(0, 0.05)) = 0.005
        _BlurEnd     ("Blur Full (m)", Range(0.01, 0.3)) = 0.08
        _BlurMax     ("Blur Max (m at 1 m)", Range(0, 0.05)) = 0.018
        _NoDepthBlur ("Blur Without Depth (0-1)", Range(0, 1)) = 0.6
        _Grain       ("Grain", Range(0, 1)) = 0.35
        _EdgeColor   ("Edge Color", Color) = (1, 1, 1, 0.55)
        _EdgeWidth   ("Edge Width (0-0.5)", Range(0, 0.2)) = 0.015
    }

    SubShader
    {
        Tags { "Queue" = "Transparent+50" "RenderType" = "Transparent" "IgnoreProjector" = "True" "VRCFallback" = "Hidden" }

        GrabPass { "_GPZSquishGlassGrab" }

        Pass
        {
            Cull Off
            ZWrite Off
            ZTest LEqual

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            UNITY_DECLARE_SCREENSPACE_TEXTURE(_GPZSquishGlassGrab);
            float4 _GPZSquishGlassGrab_TexelSize;
            // 深度は実寸（GetDimensions）で読みたいので、D3D11 ではテクスチャとして宣言する
            #if defined(SHADER_API_D3D11)
                #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED)
                    Texture2DArray _CameraDepthTexture;
                #else
                    Texture2D _CameraDepthTexture;
                #endif
                SamplerState sampler_point_clamp;
            #else
                UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            #endif
            float4 _CameraDepthTexture_TexelSize;

            float4 _Tint;
            float  _BlurStart;
            float  _BlurEnd;
            float  _BlurMax;
            float  _NoDepthBlur;
            float  _Grain;
            float4 _EdgeColor;
            float  _EdgeWidth;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv     : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos      : SV_POSITION;
                float4 grab     : TEXCOORD0;
                float4 screen   : TEXCOORD1;
                float2 uv       : TEXCOORD2;
                float  eyeDepth : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.grab = ComputeGrabScreenPos(o.pos);
                o.screen = ComputeScreenPos(o.pos);
                o.uv = v.uv;
                COMPUTE_EYEDEPTH(o.eyeDepth);
                return o;
            }

            float Hash(float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 guv = i.grab.xy / i.grab.w;

                // 後ろの物までの距離（m）。深度テクスチャが無い時は一定のボケ
                // VRChat の VR では、深度テクスチャが左右の目を横に並べた 2 倍幅で、_ScreenParams は片目ぶん。
                // 画面 UV（片目の 0〜1）で読むと別の場所の深度になるので、SV_Position のピクセル ÷ 深度テクスチャの実寸で読む
                float2 depthSize = _CameraDepthTexture_TexelSize.zw;
                #if defined(SHADER_API_D3D11)
                    #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED)
                        float depthSlices; _CameraDepthTexture.GetDimensions(depthSize.x, depthSize.y, depthSlices);
                    #else
                        _CameraDepthTexture.GetDimensions(depthSize.x, depthSize.y);
                    #endif
                #endif
                float t;
                if(depthSize.x > 16)
                {
                    float2 dpx = i.pos.xy;
                    #if UNITY_UV_STARTS_AT_TOP
                        if(_ProjectionParams.x > 0) dpx.y = _ScreenParams.y - dpx.y;
                    #else
                        if(_ProjectionParams.x < 0) dpx.y = _ScreenParams.y - dpx.y;
                    #endif
                    #if defined(SHADER_API_D3D11)
                        #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED)
                            float rawDepth = _CameraDepthTexture.SampleLevel(sampler_point_clamp, float3(dpx / depthSize, (float)unity_StereoEyeIndex), 0).r;
                        #else
                            float rawDepth = _CameraDepthTexture.SampleLevel(sampler_point_clamp, dpx / depthSize, 0).r;
                        #endif
                    #else
                        float rawDepth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, dpx / depthSize);
                    #endif
                    float scene = LinearEyeDepth(rawDepth);
                    float gap = max(scene - i.eyeDepth, 0.0);
                    t = smoothstep(_BlurStart, max(_BlurEnd, _BlurStart + 1e-3), gap);
                }
                else
                {
                    t = _NoDepthBlur;
                }

                // ボケの半径: 1 m 先で _BlurMax（m）相当の広がり → 画面の割合へ（近いほど大きく見える）
                float radius = t * _BlurMax / max(i.eyeDepth, 0.05) * UNITY_MATRIX_P._m11 * 0.5;
                float2 aspect = float2(_ScreenParams.y / _ScreenParams.x, 1.0);

                // 12 点のディスク（回転はピクセルごとのノイズで散らす）
                float rot = Hash(i.pos.xy) * 6.2831853;
                float2x2 R = float2x2(cos(rot), -sin(rot), sin(rot), cos(rot));
                static const float2 disk[12] =
                {
                    float2(-0.326, -0.406), float2(-0.840, -0.074), float2(-0.696,  0.457),
                    float2(-0.203,  0.621), float2( 0.962, -0.195), float2( 0.473, -0.480),
                    float2( 0.519,  0.767), float2( 0.185, -0.893), float2( 0.507,  0.064),
                    float2( 0.896,  0.412), float2(-0.322, -0.933), float2(-0.792, -0.598),
                };
                float3 col = UNITY_SAMPLE_SCREENSPACE_TEXTURE(_GPZSquishGlassGrab, guv).rgb;
                float  wsum = 1.0;
                [unroll] for(int k = 0; k < 12; k++)
                {
                    float2 o = mul(R, disk[k]) * radius * aspect;
                    col += UNITY_SAMPLE_SCREENSPACE_TEXTURE(_GPZSquishGlassGrab, guv + o).rgb;
                    wsum += 1.0;
                }
                col /= wsum;

                // すりガラスの曇り（色）と細かい粒
                float grain = (Hash(floor(i.uv * 512.0)) - 0.5) * 0.06 * _Grain;
                col = lerp(col, _Tint.rgb, _Tint.a * (0.35 + 0.65 * t)) + grain;

                // ふち
                float2 e = min(i.uv, 1.0 - i.uv);
                float edge = 1.0 - smoothstep(0.0, max(_EdgeWidth, 1e-4), min(e.x, e.y));
                col = lerp(col, _EdgeColor.rgb, edge * _EdgeColor.a);

                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
