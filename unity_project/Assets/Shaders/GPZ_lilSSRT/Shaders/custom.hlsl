//----------------------------------------------------------------------------------------------------------------------
// Merged GPZ + lilSSRT (RTAO + Fake Bounce Light) custom lilToon header

#ifndef LILSSRT_AO_RTAO
    #define LILSSRT_AO_RTAO
#endif

#define LIL_CUSTOM_PROPERTIES \
    float  _GPZ_DentEnable; \
    float  _GPZ_DentOn; \
    float  _GPZ_TipN; \
    float  _GPZ_Reach; \
    float4 _GPZ_Origin; \
    float4 _GPZ_Axis; \
    float  _GPZ_Segment; \
    float  _GPZ_DentRadius; \
    float  _GPZ_DentDepth; \
    float  _GPZ_DentShape; \
    float  _GPZ_DentInside; \
    float  _GPZ_DentSink; \
    float  _GPZ_DentNormal; \
    float  _GPZ_DentNormalEps; \
    float  _GPZ_DentFadeIn; \
    float  _GPZ_AvatarScale; \
    float  _GPZ_BaseScale; \
    float  _GPZ_SizeScale; \
    float4 _GPZ_BlushColor; \
    float  _GPZ_BlushCurve; \
    float  _GPZ_OccEnable; \
    float  _GPZ_OccApply; \
    float4 _GPZ_OccColor; \
    float  _GPZ_OccTraceSat; \
    float  _GPZ_OccTraceValue; \
    float4 _GPZ_OccFade; \
    float  _GPZ_OccRange; \
    float  _GPZ_OccSmooth; \
    float  _GPZ_OccSlopeBias; \
    float4 _GPZ_OccAxisA; \
    float4 _GPZ_OccAxisB; \
    float  _GPZ_OccMode; \
    float  _GPZ_UnitScale; \
    float  _GPZ_OccDebug; \
    float  _GPZ_AOEnable; \
    float  _GPZ_AOIntensity; \
    float  _GPZ_AORadius; \
    float  _GPZ_AOSamples; \
    float  _GPZ_AOBias; \
    float4 _GPZ_AORange; \
    float  _GPZ_AOCone; \
    float  _GPZ_AOJitter; \
    float  _GPZ_AOPower; \
    float  _GPZ_AOSoft; \
    float  _GPZ_AOMode; \
    float  _GPZ_AOWide; \
    float  _GPZ_CSEnable; \
    float  _GPZ_CSIntensity; \
    float  _GPZ_CSLength; \
    float  _GPZ_CSSteps; \
    float  _GPZ_CSThickness; \
    float  _GPZ_CSReject; \
    float  _GPZ_CSBias; \
    float  _GPZ_CSLightMode; \
    float4 _GPZ_CSDir; \
    float  _GPZ_CSNormalBias; \
    float  _GPZ_CSSoft; \
    float  _GPZ_CSTipFade; \
    float  _GPZ_RodEnable; \
    float  _GPZ_RodIntensity; \
    float  _GPZ_RodAO; \
    float  _GPZ_RodRadius; \
    float  _GPZ_RodSoft; \
    float  _GPZ_RodLength; \
    float  _GPZ_RodReach; \
    float  _UzumoreAmount; \
    float  _UzumoreBias; \
    float  _GPZ_TouchEnable; \
    float  _GPZ_TouchDepth; \
    float  _GPZ_TouchRadius; \
    float  _GPZ_TouchNormalEps; \
    float  _GPZ_TouchRange; \
    float  _GPZ_SquishEnable; \
    float  _GPZ_SquishUnit; \
    float  _GPZ_SquishStrength; \
    float  _GPZ_SquishMax; \
    float  _GPZ_SquishFalloff; \
    float  _GPZ_SquishSpread; \
    float  _GPZ_SquishBias; \
    float  _GPZ_SquishLayer; \
    float  _GPZ_SquishShade; \
    float  _GPZ_SquishMode; \
    float4 _GPZ_SquishGlass; \
    float4 _GPZ_SquishShadeColor; \
    float  _GPZ_SquishDist; \
    float  _GPZ_SquishDistB; \
    float  _GPZ_SquishDistD; \
    float4 _GPZ_SquishRay; \
    float4 _GPZ_SquishRayB; \
    float4 _GPZ_SquishRayD; \
    float4 _GPZ_SquishLocal; \
    float4 _GPZ_SquishLocalB; \
    float4 _GPZ_SquishLocalD; \
    float4 _GPZ_SquishChestPos; \
    float4 _GPZ_SquishChestX; \
    float4 _GPZ_SquishChestZ; \
    float4 _GPZ_SquishHipPos; \
    float4 _GPZ_SquishHipX; \
    float4 _GPZ_SquishHipZ; \
    float  _GPZ_LightEnable; \
    float  _GPZ_LightToon; \
    float  _GPZ_LightCast; \
    float  _GPZ_LightUnit; \
    float  _GPZ_LightDebug; \
    float4 _GPZ_LightPos0; \
    float4 _GPZ_LightDir0; \
    float4 _GPZ_LightPrm0; \
    float4 _GPZ_LightPos1; \
    float4 _GPZ_LightDir1; \
    float4 _GPZ_LightPrm1; \
    float4 _GPZ_LightPos2; \
    float4 _GPZ_LightDir2; \
    float4 _GPZ_LightPrm2; \
    float  _GPZ_RealEnable; \
    float  _GPZ_RealMode; \
    float  _GPZ_RealPartB; \
    float  _GPZ_RealPartT; \
    float  _GPZ_RealPartH; \
    float  _GPZ_RealRadius; \
    float  _GPZ_RealMargin; \
    float  _GPZ_RealSoft; \
    float  _GPZ_RealDepth; \
    float4 _GPZ_RealFade; \
    float4 _GPZ_RealFadeH; \
    float  _GPZ_RealJet; \
    float4 _GPZ_RealJetDir; \
    float  _GPZ_RealJetAlign; \
    float  _GPZ_RealFollow; \
    float  _GPZ_RealFollowLayer; \
    float  _GPZ_RealFollowPress; \
    float  _GPZ_RealStick; \
    float  _GPZ_RealStickDrip; \
    float  _GPZ_RealStickSize; \
    float4 _GPZ_RealStickColor; \
    float  _GPZ_RealStickRest; \
    float  _GPZ_RealStickThick; \
    float  _GPZ_CumSkin; \
    float  _GPZ_CumSkinDrip; \
    float  _GPZ_CumSkinSite; \
    float4 _GPZ_CumSkinTip; \
    float4 _GPZ_CumSkinDir; \
    float4 _GPZ_RealRestPosB; \
    float4 _GPZ_RealRestRotB; \
    float4 _GPZ_RealRestPosT; \
    float4 _GPZ_RealRestRotT; \
    float4 _GPZ_RealRestPosH; \
    float4 _GPZ_RealRestRotH; \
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

#define LILSSRT_AO_ALGORITHM (_LilSSRTAOMenuAlgorithm > 0.5 ? _LilSSRTAOMenuAlgorithm - 1.0 : _LilSSRTAOAlgorithm)
#define LILSSRT_AO_QUALITY (_LilSSRTAOMenuQuality > 0.5 ? _LilSSRTAOMenuQuality - 1.0 : _LilSSRTAOQuality)

#define LIL_CUSTOM_TEXTURES \
    TEXTURE2D(_GPZ_Mask); \
    TEXTURE2D(_GPZ_ShadowMask); \
    TEXTURE2D(_UzumoreMask); \
    TEXTURE2D(_GPZ_TouchMask); \
    SamplerState gpz_sampler_point_clamp; \
    uniform float _GPZ_EditorNoFade; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_Touch[9]; \
    uniform float4 _VRChatContact_Data_GPZ_Touch[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_TouchSelf[9]; \
    uniform float4 _VRChatContact_Data_GPZ_TouchSelf[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_SqC[9]; \
    uniform float4 _VRChatContact_Data_GPZ_SqC[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_SqH[9]; \
    uniform float4 _VRChatContact_Data_GPZ_SqH[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_Real[9]; \
    uniform float4 _VRChatContact_Data_GPZ_Real[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealT[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealT[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealH[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealH[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealL[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealL[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealLT[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealLT[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealLH[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealLH[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealTL[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealTL[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealTR[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealTR[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealLTL[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealLTL[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealLTR[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealLTR[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealBL[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealBL[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealBR[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealBR[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealHL[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealHL[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealHR[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealHR[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealLBL[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealLBL[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealLBR[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealLBR[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealLHL[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealLHL[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealLHR[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealLHR[9]; \
    uniform float4x4 _VRChatContact_Transforms_GPZ_RealJ[9]; \
    uniform float4 _VRChatContact_Data_GPZ_RealJ[9]; \
    uniform float4 _GPZ_BodyCapParams; \
    uniform float4 _GPZ_BodyCapSpread; \
    uniform float4 _GPZ_BodyCapA[8]; \
    uniform float4 _GPZ_BodyCapB[8]; \
    TEXTURE2D(_GPZ_HeightMapTex); \
    uniform float4 _GPZ_HeightMapParams; \
    uniform float4 _GPZ_HeightMapParams2; \
    uniform float4 _GPZ_HeightMapBounds; \
    uniform float4 _GPZ_HeightMapTile; \
    uniform float4 _GPZ_HeightMapTile2; \
    uniform float4x4 _GPZ_HeightMapW2L; \
    uniform float4x4 _GPZ_HeightMapL2W; \
    TEXTURE2D(_LilSSRTAOMask); \
    TEXTURE2D(_FakeBounceMask); \
    TEXTURE2D(_FakeBounceTexDown); \
    TEXTURE2D(_FakeBounceTexRight); \
    TEXTURE2D(_FakeBounceTexLeft); \
    TEXTURE2D(_FakeBounceTexFront); \
    TEXTURE2D(_FakeBounceTexBack);

#define LIL_REQUIRE_APP_POSITION
#define LIL_REQUIRE_APP_TEXCOORD0
#define LIL_REQUIRE_APP_NORMAL
#define LIL_REQUIRE_APP_TEXCOORD6
#define LIL_REQUIRE_APP_TEXCOORD7
#if defined(GPZ_REAL)
    #define LIL_REQUIRE_APP_TANGENT
#endif

#define LIL_V2F_FORCE_POSITION_WS
#define LIL_V2F_FORCE_NORMAL

#define LIL_CUSTOM_V2F_MEMBER(id0,id1,id2,id3,id4,id5,id6,id7) \
    GPZ_V2F_MEMBER(id0,id1) GPZ_V2F_SHADE(id2) GPZ_V2F_REAL(id3,id4) GPZ_V2F_REST(id5) \
    half4 ssrtData : TEXCOORD##id6;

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
    float3 lilSSRT_VertexAOFaceNormalOS();
    float3 lilSSRT_EvaluateVertexAO(float4 positionCS, float3 positionWS, float3 normalWS, float3 faceNormalWS, float2 meshUV);
#endif

#define LIL_CUSTOM_VERTEX_OS    GPZ_VERTEX_OS

#if defined(UNITY_PASS_SHADOWCASTER) || defined(UNITY_PASS_META) || defined(LIL_PASS_SHADOWCASTER_INCLUDED) || defined(LIL_PASS_META_INCLUDED) || defined(SHADER_API_MOBILE)
    #define LIL_CUSTOM_VERT_COPY \
        GPZ_VERT_COPY GPZ_VERT_COPY_SHADE GPZ_VERT_COPY_REAL GPZ_VERT_COPY_REST \
        LIL_V2F_OUT_BASE.ssrtData = 0.0;
#elif defined(LILSSRT_VERTEX_ACTIVE)
    #define LIL_CUSTOM_VERT_COPY \
        GPZ_VERT_COPY GPZ_VERT_COPY_SHADE GPZ_VERT_COPY_REAL GPZ_VERT_COPY_REST \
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
        GPZ_VERT_COPY GPZ_VERT_COPY_SHADE GPZ_VERT_COPY_REAL GPZ_VERT_COPY_REST \
        LIL_V2F_OUT_BASE.ssrtData = float4(0.0, 0.0, 0.0, length(lilHeadDirection(vertexInput.positionWS)));
#endif

#define BEFORE_MAIN2ND          GPZ_RealPixelNormal(fd, GPZ_IN_REAL0(input), GPZ_IN_REAL1(input)); GPZ_TouchPixelNormal(fd, GPZ_IN_TOUCH0(input), GPZ_IN_TOUCH1(input)); GPZ_Blush(fd, GPZ_IN_PRESS(input)); GPZ_SquishShadeApply(fd, GPZ_IN_SHADE(input)); GPZ_RealStickApply(fd, GPZ_IN_REST(input));
#define BEFORE_SHADOW           GPZ_ComputeOcclusion(fd); GPZ_ComputeLight(fd);
#define OVERRIDE_SHADOW \
    { \
        float3 gpzN0 = fd.N; \
        float3 gpzO0 = fd.origN; \
        float  gpzA0 = fd.attenuation; \
        GPZ_LightBend(fd); \
        GPZ_BendNormal(fd); \
        lilGetShading(fd LIL_SAMP_IN(sampler_MainTex)); \
        fd.N = gpzN0; \
        fd.origN = gpzO0; \
        fd.attenuation = gpzA0; \
    }
#define BEFORE_BLEND_EMISSION   GPZ_ApplyColor(fd);
#define BEFORE_FOG \
    ApplySSRTLighting(fd); \
    lilSSRT_ApplyAO(fd, input.ssrtData);
#define BEFORE_OUTPUT           GPZ_RealStickGloss(fd); GPZ_Debug(fd, GPZ_IN_PRESS(input)); GPZ_RealView(fd, GPZ_IN_PRESS(input)); GPZ_LightDebug(fd);
