//----------------------------------------------------------------------------------------------------------------------
// GPZ テッセレーション版: へこみ・もっちりの近くだけ分割する
//
// Based on lilToon (jp.lilxyzw.liltoon 2.4.1) Shader/Includes/lil_tessellation.hlsl
// MIT License, Copyright (c) 2020-present lilxyzw — https://github.com/lilxyzw/lilToon
// 変更点: 分割数を「棒（へこみ）・手（もっちり）の近くの辺 = マテリアルの分割数、遠い辺 = 1（分割しない）」にした。
//         輪郭を細かくする処理（正面を向いた面ほど減らす）は使わない。
//
// lilToon の lil_tessellation.hlsl の代わりに使う（custom_insert.hlsl で LIL_TESSELLATION_INCLUDED を先に定義して読ませない）。
// lilSubShaderInsertPost で、パス（vert の定義）の後に読む。
//----------------------------------------------------------------------------------------------------------------------
#if defined(LIL_TESSELLATION) && defined(LIL_PASS_FORWARD_NORMAL_INCLUDED) && !defined(GPZ_TESSELLATION_INCLUDED)
#define GPZ_TESSELLATION_INCLUDED

struct lilTessellationFactors {
    float edge[3] : SV_TessFactor;
    float inside : SV_InsideTessFactor;
};

//------------------------------------------------------------------------------------------------------------------------------
// どこを分割するか
// 3 本の辺それぞれが、棒・手の効く所にどれだけ近いか（0〜1）。m = 辺の中点（OS / WS）、h = 辺の半分の長さ（OS / WS）。
// 辺ごとに、その辺の両端だけで決めるので、隣の三角形と同じ値になり、すき間はできない。位置は動かす前（hull の入力）で測る
float3 GPZ_TessNear3(float3 m0, float3 m1, float3 m2, float3 w0, float3 w1, float3 w2, float3 h, float3 hW)
{
    float3 near = 0;

    // 棒のへこみ: 先端のカプセル（GPZ_Dent と同じ形）
    #if defined(GPZ_USE_DENT)
    if(_GPZ_DentEnable > 0.5 && _GPZ_DentOn > 0.5 && _GPZ_TipN >= 0)
    {
        float  invSc = 1.0 / GPZ_AvatarScale();
        float3 a  = _GPZ_Origin.xyz + _GPZ_Axis.xyz * (_GPZ_Reach * _GPZ_TipN);
        float3 ab = -_GPZ_Axis.xyz * _GPZ_Segment;
        float  invAB2 = 1.0 / max(dot(ab, ab), 1e-8);
        float  z  = GPZ_SizeScale();
        float  reach = _GPZ_DentRadius * z + abs(_GPZ_DentSink * z);
        float  band  = _GPZ_DentDepth * z + 0.02 * z;
        float3 q0 = m0 * invSc - a, q1 = m1 * invSc - a, q2 = m2 * invSc - a;
        float3 d  = float3(length(q0 - ab * saturate(dot(q0, ab) * invAB2)),
                           length(q1 - ab * saturate(dot(q1, ab) * invAB2)),
                           length(q2 - ab * saturate(dot(q2, ab) * invAB2)));
        near = saturate(1.0 - (d - h * invSc - reach) / band);
    }
    #endif

    // もっちり: 指の点（GPZ_TouchOffset3 と同じ半径）。Receiver の範囲の外の辺は 0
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
            float3 inRange = step(float3(length(w0 - rc), length(w1 - rc), length(w2 - rc)), GPZ_TouchReach(u) + hW);
            if(any(inRange > 0.5))
            {
                float radius  = max(_GPZ_TouchRadius * u, 1e-4);
                float invBand = 1.0 / (max(_GPZ_TouchDepth * u, 0.0) + 0.02 * u);
                float3 touch = 0;
                [loop] for(int j = 0; j < count; j++)
                {
                    bool other = j < nO;
                    int  i     = other ? j : j - nO;
                    GPZTouchShape sh = GPZ_TouchShape(other ? _VRChatContact_Transforms_GPZ_Touch[i] : _VRChatContact_Transforms_GPZ_TouchSelf[i], radius);
                    float3 d = float3(length(w0 - sh.c), length(w1 - sh.c), length(w2 - sh.c));
                    touch = max(touch, saturate(1.0 - (d - hW - sh.R) * invBand));
                }
                near = max(near, touch * inRange);
            }
        }
    }
    #endif
    return near;
}

//------------------------------------------------------------------------------------------------------------------------------
// Vertex Shader
appdataCopy vertTess(appdata input)
{
    return input;
}

//------------------------------------------------------------------------------------------------------------------------------
// Hull Shader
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

    // 辺の並び: x = 1-2、y = 2-0、z = 0-1。近い辺ほどマテリアルの分割数（辺の長さと最大値で決まる）に、遠ければ 1（分割しない）
    float3 near = GPZ_TessNear3((p1 + p2) * 0.5, (p2 + p0) * 0.5, (p0 + p1) * 0.5, (w1 + w2) * 0.5, (w2 + w0) * 0.5, (w0 + w1) * 0.5,
                                float3(length(p2 - p1), length(p0 - p2), length(p1 - p0)) * 0.5, float3(length(w2 - w1), length(w0 - w2), length(w1 - w0)) * 0.5);
    float4 tessFactor = 1.0;
    if(any(near > 0.0))
    {
        float3 full = min(float3(lilCalcEdgeTessFactor(w1, w2, _TessEdge), lilCalcEdgeTessFactor(w2, w0, _TessEdge), lilCalcEdgeTessFactor(w0, w1, _TessEdge)), _TessFactorMax);
        tessFactor.xyz = max(lerp(1.0, full, near), 1.0);
        tessFactor.w = (tessFactor.x + tessFactor.y + tessFactor.z) / 3.0;
    }

    // Cull out of screen
    float4 pos[3] = {vertexInput_0.positionCS, vertexInput_1.positionCS, vertexInput_2.positionCS};
    pos[0].xy = pos[0].xy/abs(pos[0].w);
    pos[1].xy = pos[1].xy/abs(pos[1].w);
    pos[2].xy = pos[2].xy/abs(pos[2].w);
    tessFactor = (pos[0].x >  1.01 && pos[1].x >  1.01 && pos[2].x >  1.01) ||
                 (pos[0].x < -1.01 && pos[1].x < -1.01 && pos[2].x < -1.01) ||
                 (pos[0].y >  1.01 && pos[1].y >  1.01 && pos[2].y >  1.01) ||
                 (pos[0].y < -1.01 && pos[1].y < -1.01 && pos[2].y < -1.01) ? 0.0 : tessFactor;

    output.edge[0] = tessFactor.x;
    output.edge[1] = tessFactor.y;
    output.edge[2] = tessFactor.z;
    output.inside  = tessFactor.w;

    return output;
}

//------------------------------------------------------------------------------------------------------------------------------
// Domain Shader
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
