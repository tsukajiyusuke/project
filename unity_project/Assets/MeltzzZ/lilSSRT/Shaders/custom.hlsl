//----------------------------------------------------------------------------------------------------------------------
// lilSSRT custom shader properties

#define LIL_CUSTOM_PROPERTIES \
    float _LilSSRTAO; \
    float _LilSSRTAOStrength; \
    float _LilSSRTAOContrast; \
    float _LilSSRTAORadius; \
    float _LilSSRTAOMenuStrength; \
    float _LilSSRTAOMenuRadius; \
    float _LilSSRTAOMenuOff; \
    float _LilSSRTAODualRadius; \
    float _LilSSRTAONearRadius; \
    float _LilSSRTAONearStrength; \
    float _LilSSRTAOSecondaryRadius; \
    float _LilSSRTAOSecondaryStrength; \
    float4 _LilSSRTAOSecondaryColor; \
    float _LilSSRTAOTertiaryRadius; \
    float _LilSSRTAOTertiaryStrength; \
    float4 _LilSSRTAOTertiaryColor; \
    float _LilSSRTAODepthBias; \
    float _LilSSRTAOSpread; \
    float _LilSSRTAOJitter; \
    float _LilSSRTAOInvertMask; \
    float _LilSSRTAOMaskStrength; \
    float _LilSSRTAOFOVAdjust; \
    float _LilSSRTAOFOV; \
    float _LilSSRTAODistanceFadeMin; \
    float _LilSSRTAODistanceFadeMax; \
    float4 _LilSSRTAOColor; \
    float _LilSSRTAOUseBandColors; \
    float4 _LilSSRTAOSingleColor; \
    float _LilSSRTAODebugMode; \
    float _LilSSRTAOSampleJitter; \
    float _LilSSRTAODenoise; \
    float _LilSSRTAOQuality; \
    float _LilSSRTAOVertexTwoPhase; \
    float _LilSSRTAODynSupport; \
    float _LilSSRTPatchReferenceMode; \
    float _LilSSRTAOAlgorithm; \
    float _LilSSRTAOMenuAlgorithm; \
    float _LilSSRTAOMenuQuality; \
    float _LilSSRTAOVertexTessellation; \
    float _LilSSRTSSRTAORays; \
    float _LilSSRTXeGTAOSlices; \
    float _LilSSRTSSRTAOSteps; \
    float _LilSSRTSSRTAOThickness; \
    float _LilSSRTAOMinOccluderHeight; \
    float _LilSSRTSSRTAOTransparentReduce; \
    float _LilSSRTSSRTAOHitMode; \
    float _LilSSRTSSRTAOIntensity; \
    float _LilSSRTAODepthReject; \
    float _LilSSRTAONoiseStability; \
    float _LilSSRTAOHitSpread; \
    float _VRChatMirrorMode; \
    float _FakeBounceLight; \
    float _FakeBouncePreventBlowout; \
    float _FakeBounceStrength; \
    float _FakeBounceBlur; \
    float _FakeBounceBlendMode; \
    float _FakeBounceInvertMask; \
    float _FakeBounceMaskStrength; \
    float _FakeBouncePower; \
    float _FakeBounceNormalBlend; \
    float4 _FakeBounceColor;

// The settings AO runs with. The AO menu animates the _LilSSRTAOMenu* values per renderer as value + 1;
// 0 keeps the material's own setting, so every material keeps its own values under "Default". 0 is also
// what a material or a stale shader without these properties reads.
#define LILSSRT_AO_ALGORITHM (_LilSSRTAOMenuAlgorithm > 0.5 ? _LilSSRTAOMenuAlgorithm - 1.0 : _LilSSRTAOAlgorithm)
#define LILSSRT_AO_QUALITY (_LilSSRTAOMenuQuality > 0.5 ? _LilSSRTAOMenuQuality - 1.0 : _LilSSRTAOQuality)

#define LIL_CUSTOM_TEXTURES \
    TEXTURE2D(_LilSSRTAOMask); \
    TEXTURE2D(_FakeBounceMask); \
    TEXTURE2D(_FakeBounceTexDown); \
    TEXTURE2D(_FakeBounceTexRight); \
    TEXTURE2D(_FakeBounceTexLeft); \
    TEXTURE2D(_FakeBounceTexFront); \
    TEXTURE2D(_FakeBounceTexBack);

// Add vertex shader input
//#define LIL_REQUIRE_APP_POSITION
//#define LIL_REQUIRE_APP_TEXCOORD0
//#define LIL_REQUIRE_APP_TEXCOORD1
//#define LIL_REQUIRE_APP_TEXCOORD2
//#define LIL_REQUIRE_APP_TEXCOORD3
//#define LIL_REQUIRE_APP_TEXCOORD4
//#define LIL_REQUIRE_APP_TEXCOORD5
//#define LIL_REQUIRE_APP_TEXCOORD6
//#define LIL_REQUIRE_APP_TEXCOORD7
//#define LIL_REQUIRE_APP_COLOR
//#define LIL_REQUIRE_APP_NORMAL
//#define LIL_REQUIRE_APP_TANGENT
#if defined(LILSSRT_EVAL_VERTEX)
    #define LIL_REQUIRE_APP_NORMAL
#endif

// Add vertex shader output
//#define LIL_V2F_FORCE_TEXCOORD0
//#define LIL_V2F_FORCE_TEXCOORD1
//#define LIL_V2F_FORCE_POSITION_OS
//#define LIL_V2F_FORCE_POSITION_WS
//#define LIL_V2F_FORCE_POSITION_SS
//#define LIL_V2F_FORCE_NORMAL
//#define LIL_V2F_FORCE_TANGENT
//#define LIL_V2F_FORCE_BITANGENT

#if defined(LILSSRT_AO_RTAO)
    #define LIL_CUSTOM_V2F_MEMBER(id0,id1,id2,id3,id4,id5,id6,id7) \
        half4 ssrtData : TEXCOORD##id0;
#else
    #define LIL_CUSTOM_V2F_MEMBER(id0,id1,id2,id3,id4,id5,id6,id7)
#endif

#if defined(LILSSRT_EVAL_VERTEX) \
    && !defined(LIL_FUR) \
    && !defined(LIL_GEM) \
    && (!defined(LIL_TESSELLATION) || defined(LILSSRT_AO_TESSELLATION)) \
    && !defined(LIL_REFRACTION) \
    && !defined(UNITY_PASS_SHADOWCASTER) \
    && !defined(UNITY_PASS_META) \
    && !defined(LIL_PASS_SHADOWCASTER_INCLUDED) \
    && !defined(LIL_PASS_META_INCLUDED) \
    && !defined(SHADER_API_MOBILE)
    #define LILSSRT_VERTEX_ACTIVE
    // Object-space handoff from the AO tessellation domain shader (ssrt_tessellation.hlsl):
    // the flat triangle normal. Zero when the vertex was not produced by the AO tessellation path.
    float3 lilSSRT_VertexAOFaceNormalOS();
    float3 lilSSRT_EvaluateVertexAO(float4 positionCS, float3 positionWS, float3 normalWS, float3 faceNormalWS, float2 meshUV);
#endif

#if !defined(LILSSRT_AO_RTAO)
    #define LIL_CUSTOM_VERT_COPY
#elif defined(UNITY_PASS_SHADOWCASTER) || defined(UNITY_PASS_META) || defined(LIL_PASS_SHADOWCASTER_INCLUDED) || defined(LIL_PASS_META_INCLUDED) || defined(SHADER_API_MOBILE)
    #define LIL_CUSTOM_VERT_COPY \
        LIL_V2F_OUT_BASE.ssrtData = 0.0;
#elif defined(LILSSRT_VERTEX_ACTIVE)
    // Expanded inside vert() after LIL_SETUP_INSTANCE_ID, so the object-to-world
    // transforms below use the correct instanced matrix. doNormalize = false keeps a
    // zero normal at zero instead of producing NaN.
    #define LIL_CUSTOM_VERT_COPY \
        LIL_V2F_OUT_BASE.ssrtData = float4( \
            lilSSRT_EvaluateVertexAO( \
                vertexInput.positionCS, \
                vertexInput.positionWS, \
                vertexNormalInput.normalWS, \
                lilTransformNormalOStoWS(lilSSRT_VertexAOFaceNormalOS(), false), \
                input.uv0.xy), \
            length(lilHeadDirection(vertexInput.positionWS)));
#else
    #define LIL_CUSTOM_VERT_COPY \
        LIL_V2F_OUT_BASE.ssrtData = float4(0.0, 0.0, 0.0, length(lilHeadDirection(vertexInput.positionWS)));
#endif

// Inserting a process into the vertex shader
//#define LIL_CUSTOM_VERTEX_OS
//#define LIL_CUSTOM_VERTEX_WS

// Inserting a process into pixel shader
#define BEFORE_FOG \
    ApplySSRTLighting(fd);

#if defined(LILSSRT_AO_RTAO)
    #undef BEFORE_FOG
    #define BEFORE_FOG \
        ApplySSRTLighting(fd); \
        lilSSRT_ApplyAO(fd, input.ssrtData);
#endif
