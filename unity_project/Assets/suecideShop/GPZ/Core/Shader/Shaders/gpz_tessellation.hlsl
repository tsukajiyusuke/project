// Based on lilToon (jp.lilxyzw.liltoon 2.4.1) Shader/Includes/lil_tessellation.hlsl
// MIT License, Copyright (c) 2020-present lilxyzw — https://github.com/lilxyzw/lilToon
// 変更点: 分割数を「棒（へこみ）・手（もっちり）の近くの辺 = マテリアルの分割数、遠い辺 = 1（分割しない）」にした。
//         輪郭を細かくする処理（正面を向いた面ほど減らす）は使わない。
#if defined(LIL_TESSELLATION) && defined(LIL_PASS_FORWARD_NORMAL_INCLUDED) && !defined(GPZ_TESSELLATION_INCLUDED)
#define GPZ_TESSELLATION_INCLUDED

struct lilTessellationFactors {
    float edge[3] : SV_TessFactor;
    float inside : SV_InsideTessFactor;
};

float3 GPZ_EdgePointSq(float3 c0, float3 c1, float3 c2, float3 g0, float3 g1, float3 g2, float3 inv, float3 q)
{
    float3 v0 = q - c0, v1 = q - c1, v2 = q - c2;
    v0 -= g0 * clamp(dot(v0, g0) * inv.x, -1.0, 1.0);
    v1 -= g1 * clamp(dot(v1, g1) * inv.y, -1.0, 1.0);
    v2 -= g2 * clamp(dot(v2, g2) * inv.z, -1.0, 1.0);
    return float3(dot(v0, v0), dot(v1, v1), dot(v2, v2));
}

float3 GPZ_EdgeAxisSq(float3 c0, float3 c1, float3 c2, float3 g0, float3 g1, float3 g2, float3 inv, float3 a, float3 ab, float invAB2)
{
    float3 v0 = a + ab * saturate(dot(c0 - a, ab) * invAB2) - c0;
    float3 v1 = a + ab * saturate(dot(c1 - a, ab) * invAB2) - c1;
    float3 v2 = a + ab * saturate(dot(c2 - a, ab) * invAB2) - c2;
    v0 -= g0 * clamp(dot(v0, g0) * inv.x, -1.0, 1.0);
    v1 -= g1 * clamp(dot(v1, g1) * inv.y, -1.0, 1.0);
    v2 -= g2 * clamp(dot(v2, g2) * inv.z, -1.0, 1.0);
    return float3(dot(v0, v0), dot(v1, v1), dot(v2, v2));
}

float3 GPZ_EdgeSplit3(float3 p0, float3 p1, float3 p2, float3 w0, float3 w1, float3 w2)
{
    float3 split = 0;

    #if defined(GPZ_USE_REAL)
        bool gpzReal = _GPZ_RealMode > 0.5;
    #else
        bool gpzReal = false;
    #endif

    #if defined(GPZ_USE_DENT)
    if(!gpzReal && _GPZ_DentEnable > 0.5 && _GPZ_DentOn > 0.5 && _GPZ_TipN >= 0)
    {
        float  invSc = 1.0 / GPZ_AvatarScale();
        float3 a  = _GPZ_Origin.xyz + _GPZ_Axis.xyz * (_GPZ_Reach * _GPZ_TipN);
        float3 ab = -_GPZ_Axis.xyz * _GPZ_Segment;
        float  invAB2 = 1.0 / max(dot(ab, ab), 1e-8);
        float  z  = GPZ_SizeScale();
        float  rIn  = _GPZ_DentRadius * z + abs(_GPZ_DentSink * z);
        float  rOut = rIn + _GPZ_DentDepth * z + 0.02 * z;
        float  k  = 0.5 * invSc;
        float3 c0 = (p1 + p2) * k, c1 = (p2 + p0) * k, c2 = (p0 + p1) * k;
        float3 g0 = (p2 - p1) * k, g1 = (p0 - p2) * k, g2 = (p1 - p0) * k;
        float3 inv = 1.0 / max(float3(dot(g0, g0), dot(g1, g1), dot(g2, g2)), 1e-12);
        float3 d2 = GPZ_EdgeAxisSq(c0, c1, c2, g0, g1, g2, inv, a, ab, invAB2);
        split = saturate((rOut * rOut - d2) / (rOut * rOut - rIn * rIn));
    }
    #endif

    #if (defined(GPZ_USE_REAL) && defined(GPZ_USE_DENT)) || defined(GPZ_USE_TOUCH)
    float3 m0 = (w1 + w2) * 0.5, m1 = (w2 + w0) * 0.5, m2 = (w0 + w1) * 0.5;
    float3 h0 = (w2 - w1) * 0.5, h1 = (w0 - w2) * 0.5, h2 = (w1 - w0) * 0.5;
    float3 invH = 1.0 / max(float3(dot(h0, h0), dot(h1, h1), dot(h2, h2)), 1e-12);
    #endif

    #if defined(GPZ_USE_REAL) && defined(GPZ_USE_DENT)
    [loop] for(int ri = 0; ri < 3 && gpzReal; ri++)
    {
        GPZRealRod rod;
        bool has = ri == 0 ? GPZ_RealRodB(rod) : ri == 1 ? GPZ_RealRodT(rod) : GPZ_RealRodH(rod);
        if(has)
        {
            float  u  = GPZ_RealUnit();
            float3 ab = rod.b - rod.a;
            float  invAB2 = 1.0 / max(dot(ab, ab), 1e-8);
            float  rIn  = rod.R + (_GPZ_RealMargin + _GPZ_RealSoft) * u;
            float  rOut = rIn + _GPZ_RealDepth * u + 0.02 * u;
            float3 d2 = GPZ_EdgeAxisSq(m0, m1, m2, h0, h1, h2, invH, rod.a, ab, invAB2);
            split = max(split, saturate((rOut * rOut - d2) / (rOut * rOut - rIn * rIn)));
        }
    }
    #endif

    #if defined(GPZ_USE_TOUCH)
    if(_GPZ_TouchEnable > 0.5 && _GPZ_TouchDepth > 0)
    {
        int nO = clamp(asint(_VRChatContact_Data_GPZ_Touch[GPZ_TOUCH_MAX].y), 0, GPZ_TOUCH_MAX);
        int nS = clamp(asint(_VRChatContact_Data_GPZ_TouchSelf[GPZ_TOUCH_MAX].y), 0, GPZ_TOUCH_MAX);
        int count = nO + nS;
        if(count > 0)
        {
            float  u  = GPZ_TouchUnit();
            float3 rc = nO > 0 ? _VRChatContact_Transforms_GPZ_Touch[GPZ_TOUCH_MAX]._m03_m13_m23 : _VRChatContact_Transforms_GPZ_TouchSelf[GPZ_TOUCH_MAX]._m03_m13_m23;
            float  reach = GPZ_TouchReach(u);
            float3 inRange = step(GPZ_EdgePointSq(m0, m1, m2, h0, h1, h2, invH, rc), reach * reach);
            if(any(inRange > 0.5))
            {
                float rIn  = max(_GPZ_TouchRadius * u, 1e-4);
                float rOut = rIn + max(_GPZ_TouchDepth * u, 0.0) + 0.02 * u;
                float out2 = rOut * rOut;
                float invSpan = 1.0 / (out2 - rIn * rIn);
                float3 touch = 0;
                [loop] for(int j = 0; j < count; j++)
                {
                    bool other = j < nO;
                    int  i     = other ? j : j - nO;
                    GPZTouchShape sh = GPZ_TouchShape(other ? _VRChatContact_Transforms_GPZ_Touch[i] : _VRChatContact_Transforms_GPZ_TouchSelf[i], rIn);
                    touch = max(touch, saturate((out2 - GPZ_EdgePointSq(m0, m1, m2, h0, h1, h2, invH, sh.c)) * invSpan));
                }
                split = max(split, touch * inRange);
            }
        }
    }
    #endif
    return split;
}

appdataCopy vertTess(appdata input)
{
    return input;
}

[domain("tri")]
[partitioning("integer")]
[outputtopology("triangle_cw")]
[patchconstantfunc("hullConst")]
[outputcontrolpoints(3)]
appdataCopy hull(InputPatch<appdataCopy, 3> input, uint id : SV_OutputControlPointID)
{
    return input[id];
}

lilTessellationFactors hullConst(InputPatch<appdataCopy, 3> input)
{
    lilTessellationFactors output;
    LIL_INITIALIZE_STRUCT(lilTessellationFactors, output);
    LIL_SETUP_INSTANCE_ID(input[0]);

    if(_Invisible) return output;

    LIL_VERTEX_POSITION_INPUTS(input[0].positionOS, vertexInput_0);
    LIL_VERTEX_POSITION_INPUTS(input[1].positionOS, vertexInput_1);
    LIL_VERTEX_POSITION_INPUTS(input[2].positionOS, vertexInput_2);

    float3 p0 = input[0].positionOS.xyz, p1 = input[1].positionOS.xyz, p2 = input[2].positionOS.xyz;
    float3 w0 = lilToAbsolutePositionWS(vertexInput_0.positionWS);
    float3 w1 = lilToAbsolutePositionWS(vertexInput_1.positionWS);
    float3 w2 = lilToAbsolutePositionWS(vertexInput_2.positionWS);

    float3 split = GPZ_EdgeSplit3(p0, p1, p2, w0, w1, w2);
    float4 tessFactor = 1.0;
    if(any(split > 0.0))
    {
        float3 full = min(float3(lilCalcEdgeTessFactor(w1, w2, _TessEdge), lilCalcEdgeTessFactor(w2, w0, _TessEdge), lilCalcEdgeTessFactor(w0, w1, _TessEdge)), _TessFactorMax);
        tessFactor.xyz = max(1.0 + (full - 1.0) * split, 1.0);
        tessFactor.w = (tessFactor.x + tessFactor.y + tessFactor.z) / 3.0;
    }

    float4 pos[3] = {vertexInput_0.positionCS, vertexInput_1.positionCS, vertexInput_2.positionCS};
    pos[0].xy = pos[0].xy/abs(pos[0].w);
    pos[1].xy = pos[1].xy/abs(pos[1].w);
    pos[2].xy = pos[2].xy/abs(pos[2].w);
    bool gpzKeep = false;
    #if defined(GPZ_USE_UZUMORE)
        gpzKeep = _UzumoreAmount > 0 && min(pos[0].w, min(pos[1].w, pos[2].w)) < _ProjectionParams.y + _UzumoreBias + 0.05;
    #endif
    tessFactor = !gpzKeep && (
                 (pos[0].x >  1.01 && pos[1].x >  1.01 && pos[2].x >  1.01) ||
                 (pos[0].x < -1.01 && pos[1].x < -1.01 && pos[2].x < -1.01) ||
                 (pos[0].y >  1.01 && pos[1].y >  1.01 && pos[2].y >  1.01) ||
                 (pos[0].y < -1.01 && pos[1].y < -1.01 && pos[2].y < -1.01)) ? 0.0 : tessFactor;

    output.edge[0] = tessFactor.x;
    output.edge[1] = tessFactor.y;
    output.edge[2] = tessFactor.z;
    output.inside  = tessFactor.w;

    return output;
}

[domain("tri")]
#if defined(LIL_ONEPASS_OUTLINE)
v2g domain(lilTessellationFactors hsConst, const OutputPatch<appdataCopy, 3> input, float3 bary : SV_DomainLocation)
#else
v2f domain(lilTessellationFactors hsConst, const OutputPatch<appdataCopy, 3> input, float3 bary : SV_DomainLocation)
#endif
{
    appdata output;
    LIL_INITIALIZE_STRUCT(appdata, output);
    LIL_TRANSFER_INSTANCE_ID(input[0], output);

    #if defined(LIL_APP_POSITION)
        LIL_TRI_INTERPOLATION(input,output,bary,positionOS);
    #endif
    #if defined(LIL_APP_TEXCOORD0)
        LIL_TRI_INTERPOLATION(input,output,bary,uv0);
    #endif
    #if defined(LIL_APP_TEXCOORD1)
        LIL_TRI_INTERPOLATION(input,output,bary,uv1);
    #endif
    #if defined(LIL_APP_TEXCOORD2)
        LIL_TRI_INTERPOLATION(input,output,bary,uv2);
    #endif
    #if defined(LIL_APP_TEXCOORD3)
        LIL_TRI_INTERPOLATION(input,output,bary,uv3);
    #endif
    #if defined(LIL_APP_TEXCOORD4)
        LIL_TRI_INTERPOLATION(input,output,bary,uv4);
    #endif
    #if defined(LIL_APP_TEXCOORD5)
        LIL_TRI_INTERPOLATION(input,output,bary,uv5);
    #endif
    #if defined(LIL_APP_TEXCOORD6)
        LIL_TRI_INTERPOLATION(input,output,bary,uv6);
    #endif
    #if defined(LIL_APP_TEXCOORD7)
        LIL_TRI_INTERPOLATION(input,output,bary,uv7);
    #endif
    #if defined(LIL_APP_COLOR)
        LIL_TRI_INTERPOLATION(input,output,bary,color);
    #endif
    #if defined(LIL_APP_NORMAL)
        LIL_TRI_INTERPOLATION(input,output,bary,normalOS);
    #endif
    #if defined(LIL_APP_TANGENT)
        LIL_TRI_INTERPOLATION(input,output,bary,tangentOS);
    #endif
    #if defined(LIL_APP_VERTEXID)
        output.vertexID = input[0].vertexID;
    #endif
    #if defined(LIL_APP_PREVPOS)
        LIL_TRI_INTERPOLATION(input,output,bary,previousPositionOS);
    #endif
    #if defined(LIL_APP_PREVEL)
        LIL_TRI_INTERPOLATION(input,output,bary,precomputedVelocity);
    #endif

    output.normalOS = normalize(output.normalOS);
    float3 pt[3];
    for(int i = 0; i < 3; i++)
        pt[i] = input[i].normalOS * (dot(input[i].positionOS.xyz, input[i].normalOS) - dot(output.positionOS.xyz, input[i].normalOS) - _TessShrink*0.01);
    output.positionOS.xyz += (pt[0] * bary.x + pt[1] * bary.y + pt[2] * bary.z) * _TessStrength;

    return vert(output);
}

#endif
