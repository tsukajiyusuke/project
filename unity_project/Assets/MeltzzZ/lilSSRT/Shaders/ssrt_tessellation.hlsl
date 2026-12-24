#ifndef LIL_TESSELLATION_INCLUDED
#define LIL_TESSELLATION_INCLUDED

//------------------------------------------------------------------------------------------------------------------------------
// Tessellation

//------------------------------------------------------------------------------------------------------------------------------
// Structure
struct lilTessellationFactors {
    float edge[3] : SV_TessFactor;
    float inside : SV_InsideTessFactor;
};

#define LILSSRT_TESSELLATION_X3_DISTANCE 1.25
#define LILSSRT_TESSELLATION_X2_DISTANCE 4.0

float lilSSRT_DistanceTessellationFactor(float3 positionWS0, float3 positionWS1, float maxFactor)
{
    float3 edgeCenterWS = (positionWS0 + positionWS1) * 0.5;
    float cameraDistance = length(lilHeadDirection(edgeCenterWS));

    if(maxFactor >= 3.0 && cameraDistance <= LILSSRT_TESSELLATION_X3_DISTANCE) return 3.0;
    if(cameraDistance <= LILSSRT_TESSELLATION_X2_DISTANCE) return 2.0;
    return 1.0;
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

    // Explicit x2/x3 modes select the maximum factor. Auto uses x2 for
    // Low/Medium and x3 for High or a manually selected higher Vertex quality.
    float maxFactor = _LilSSRTAOVertexTessellation >= 2.5 ? 3.0 : 2.0;
    if(_LilSSRTAOVertexTessellation < 0.5 && lilSSRT_DynShaderQuality() > 1) maxFactor = 3.0;
    float4 tessFactor;
    tessFactor.x = lilSSRT_DistanceTessellationFactor(vertexInput_1.positionWS, vertexInput_2.positionWS, maxFactor);
    tessFactor.y = lilSSRT_DistanceTessellationFactor(vertexInput_2.positionWS, vertexInput_0.positionWS, maxFactor);
    tessFactor.z = lilSSRT_DistanceTessellationFactor(vertexInput_0.positionWS, vertexInput_1.positionWS, maxFactor);
    tessFactor.w = max(tessFactor.x, max(tessFactor.y, tessFactor.z));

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

#if defined(LIL_APP_POSITION) && defined(LILSSRT_VERTEX_ACTIVE)
    // Flat triangle normal for the Vertex AO evaluator, unnormalized (it zero-checks and normalizes).
    // Object space; LIL_MATRIX_M is not used here because instancing is not set up in the domain stage.
    lilSSRT_TessAOFaceNormalOS = cross(input[1].positionOS.xyz - input[0].positionOS.xyz, input[2].positionOS.xyz - input[0].positionOS.xyz);
#endif

    return vert(output);
}

#endif
