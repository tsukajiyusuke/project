Shader "VRGame/UI/VrControllerTopmost"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (0.85, 0.85, 0.88, 1)
        _MainTex ("Main Tex (Fallback)", 2D) = "white" {}
        _Color ("Color (Fallback)", Color) = (1, 1, 1, 1)
        _AmbientStrength ("Ambient Strength", Range(0.1, 1.0)) = 0.45
        _SpecStrength ("Specular Strength", Range(0.0, 1.0)) = 0.25
    }

    SubShader
    {
        Tags
        {
            "Queue"="Overlay+10"
            "IgnoreProjector"="True"
            "RenderType"="Opaque"
        }

        Cull Back
        ZWrite On
        ZTest LEqual
        Blend Off

        Pass
        {
            Name "VrControllerTopmostPass"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0

            #include "UnityCG.cginc"

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float3 normal   : NORMAL;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos      : SV_POSITION;
                float3 worldN   : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
                float2 uv       : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _BaseMap;
            float4 _BaseMap_ST;
            fixed4 _BaseColor;
            sampler2D _MainTex;
            fixed4 _Color;
            float _AmbientStrength;
            float _SpecStrength;

            v2f vert(appdata_t v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float4 clipPos = UnityObjectToClipPos(v.vertex);

                // Compress clip-space depth into the closest 2% near band so the entire 3D controller
                // renders strictly in front of ALL 3D scene geometry & SettingsMenuUI (Queue=4000)
                // while preserving 100% accurate ZWrite/ZTest self-occlusion between shell, trigger, grip & buttons!
                float ndcZ = clipPos.z / max(1e-5, clipPos.w);
                #if defined(UNITY_REVERSED_Z)
                    clipPos.z = lerp(0.980, 0.999, saturate(ndcZ)) * clipPos.w;
                #else
                    clipPos.z = lerp(-0.999, -0.980, saturate(ndcZ * 0.5 + 0.5)) * clipPos.w;
                #endif

                o.pos = clipPos;
                o.worldN = UnityObjectToWorldNormal(v.normal);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.uv = TRANSFORM_TEX(v.texcoord, _BaseMap);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 N = normalize(i.worldN);
                float3 V = normalize(_WorldSpaceCameraPos - i.worldPos);

                // Clean camera-relative key + sky/ground studio lighting so controllers look crisp from any angle
                float3 L1 = normalize(float3(0.35, 0.80, 0.45));
                float3 L2 = normalize(float3(-0.45, 0.35, -0.60));
                float ndl1 = saturate(dot(N, L1));
                float ndl2 = saturate(dot(N, L2));
                float hemi = saturate(N.y * 0.5 + 0.5);

                float3 H = normalize(L1 + V);
                float spec = pow(saturate(dot(N, H)), 24.0) * _SpecStrength;

                fixed3 texCol = tex2D(_BaseMap, i.uv).rgb * tex2D(_MainTex, i.uv).rgb;
                fixed3 albedo = texCol * _BaseColor.rgb * _Color.rgb;

                float lightVal = _AmbientStrength * lerp(0.75, 1.15, hemi) + ndl1 * 0.55 + ndl2 * 0.22;
                fixed3 finalRgb = saturate(albedo * lightVal + spec.xxx);
                return fixed4(finalRgb, 1.0);
            }
            ENDCG
        }
    }
}
