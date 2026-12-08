//----------------------------------------------------------------------------------------------------------------------
// GPZ/lilToon フック定義
// パスで分ける処理は custom_insert.hlsl に書く。
//----------------------------------------------------------------------------------------------------------------------

// 全部 uniform（キーワードは使わない）。アニメで書ける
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
    float4 _GPZ_LightPrm2;

// _GPZ_EditorNoFade: エディタの Scene ビューで描く時だけ 1（距離で薄くしない）。グローバルの値なのでマテリアルには入らない（焼き込みもしない）
// gpz_sampler_point_clamp: 深度テクスチャ用の inline sampler（名前から Unity が point / clamp を割り当てる）
// _VRChatContact_*_GPZ_SqC / SqH: 板つぶれ（GPZ_Squish）。胸・腰に置いた Receiver 自身の今の位置・向き（[8]）を読む。
// _VRChatContact_*: もっちり（Material Contacts）。VRChat が MaterialPropertyBlock で書くので、マテリアルの cbuffer の外に置く。
// 形は公式の仕様（Transforms / Data とも 9 個）。SDK の include は使わない（古い SDK でシェーダーが壊れないように）
#define LIL_CUSTOM_TEXTURES \
    TEXTURE2D(_GPZ_Mask); \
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
    uniform float4 _VRChatContact_Data_GPZ_SqH[9];

// 頂点入力（ShadowCaster でも uv0 / 法線を使う）
#define LIL_REQUIRE_APP_POSITION
#define LIL_REQUIRE_APP_TEXCOORD0
#define LIL_REQUIRE_APP_NORMAL

// SSAO / Contact Shadow はワールド座標と法線から始める
#define LIL_V2F_FORCE_POSITION_WS
#define LIL_V2F_FORCE_NORMAL

// v2f に足す物と頂点の処理は、パスと機能（GPZ_NO_* キーワード）で変わるので custom_insert.hlsl で決める（マクロはパスの中で展開される）
#define LIL_CUSTOM_V2F_MEMBER(id0,id1,id2,id3,id4,id5,id6,id7) GPZ_V2F_MEMBER(id0,id1) GPZ_V2F_SHADE(id2)
#define LIL_CUSTOM_VERTEX_OS    GPZ_VERTEX_OS
#define LIL_CUSTOM_VERT_COPY    GPZ_VERT_COPY GPZ_VERT_COPY_SHADE

// フラグメント: 使わないパス・機能では空（custom_insert.hlsl）
#define BEFORE_MAIN2ND          GPZ_TouchPixelNormal(fd, GPZ_IN_TOUCH0(input), GPZ_IN_TOUCH1(input)); GPZ_Blush(fd, GPZ_IN_PRESS(input)); GPZ_SquishShadeApply(fd, GPZ_IN_SHADE(input));
#define BEFORE_SHADOW           GPZ_ComputeOcclusion(fd); GPZ_ComputeLight(fd);
// トゥーン陰影への注入: lilGetShading の前後で法線を曲げて戻す（GPZ_Light は落ち影の割合も弱めて戻す）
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
#define BEFORE_OUTPUT           GPZ_Debug(fd, GPZ_IN_PRESS(input)); GPZ_LightDebug(fd);
