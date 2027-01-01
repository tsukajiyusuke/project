//----------------------------------------------------------------------------------------------------------------------
// lilSSRT AO (variant version 4)
//
// Three evaluators share this file, chosen per draw from the material's algorithm (see lilSSRT_DynAlgorithm):
//   GTAO  : horizon-based GTAO (XeGTAO algorithm 1) with cosine-weighted analytic integration.
//   RTAO  : screen-space ray marching of cosine-weighted hemisphere rays against the depth buffer.
//   Patch : three-point patches integrated over the inner disk and outer annuli.
// LILSSRT_AO_RTAO marks the AO shader families; the AO-off family includes this file without it.
// All reconstruct view-space positions from the depth texture, so they are correct under VR asymmetric
// projections and mirror (oblique) projections as long as lilLinearEyeDepth is.
//
// Pixel evaluation shares one AO evaluation across each 2x2 pixel quad (ddx_fine/ddy_fine):
// every lane evaluates a quarter of the directions and the results are merged with a bilateral weight.
// Vertex samples are independent. Adaptive AO can also run the pixel evaluator on a quad.

#define LILSSRT_PI 3.14159265359
#define LILSSRT_HALF_PI (LILSSRT_PI * 0.5)
#define LILSSRT_TWO_PI (LILSSRT_PI * 2.0)
#define LILSSRT_GOLDEN_ANGLE 2.39996322973
#define LILSSRT_EPSILON 0.0001

#define LILSSRT_DEBUG_OFF 0
#define LILSSRT_DEBUG_AO_ONLY 1
#define LILSSRT_DEBUG_DEPTH 2
#define LILSSRT_DEBUG_SCREEN_UV 3
#define LILSSRT_DEBUG_VERTEX_EYE 4
#define LILSSRT_DEBUG_VERTEX_SCREEN_UV 5
#define LILSSRT_DEBUG_VERTEX_AO_RAW 6
#define LILSSRT_DEBUG_QUAD_WEIGHT 7
#define LILSSRT_DEBUG_BENT_NORMAL 8
#define LILSSRT_DEBUG_ADAPTIVE_PIXEL_WEIGHT 9
#define LILSSRT_BLEND_ADD 0
#define LILSSRT_BLEND_SCREEN 1
#define LILSSRT_BLEND_MULTIPLY 2
#define LILSSRT_BLEND_REPLACE 3
#define LILSSRT_BLEND_COLOR_BOOST 4

//----------------------------------------------------------------------------------------------------------------------
// Calibration constants. These keep the look of materials tuned for the version 3 heuristic evaluators
// without rewriting their Radius / Strength values. Adjust here only.

// Occlusion below this is treated as zero so flat surfaces stay clean.
#define LILSSRT_GTAO_DEAD_ZONE 0.02
#define LILSSRT_GTAO_VERTEX_DEAD_ZONE 0.005
#define LILSSRT_RTAO_DEAD_ZONE 0.005
// XeGTAO thin occluder compensation (0 = off, 0.7 = strong).
#define LILSSRT_GTAO_THIN_OCCLUDER 0.2
// First sample distance in pixels (XeGTAO pixelTooCloseThreshold).
#define LILSSRT_MIN_STEP_PX 1.3
// RTAO angle bias (sine): a hit must rise above the geometric tangent plane by more than this slope.
// Rejects self-hits from depth quantization and from shading normals that differ from the triangle.
#define LILSSRT_RTAO_ANGLE_BIAS 0.1
// Reference search span for contact and mid-range sampling.
#define LILSSRT_CONTACT_SEARCH_RADIUS 0.04
// Vertex height and penetration ramps stop growing once each band reaches its reference radius.
// These are the RTAO values; the GTAO evaluator sets its own around its definition.
#define LILSSRT_VERTEX_MIN_OCCLUDER 0.3
#define LILSSRT_VERTEX_MIN_OCCLUDER_FADE 0.9
// Vertex RTAO penetration ramp as a fraction of that length.
#define LILSSRT_VERTEX_HIT_RAMP 0.3
// Vertex evaluation blends the exact (max-horizon / first-hit) occlusion towards the average over the
// samples of each direction. The average varies smoothly with the distance to an occluder, so adjacent
// vertices get similar values and the interpolated result has no triangle-shaped steps.
#define LILSSRT_VERTEX_SOFTNESS 0.65
// The softened vertex estimate reads lighter than the exact one; LILSSRT_VERTEX_GAIN (below) restores the
// overall strength. Measured against the previous evaluators at identical settings: RTAO needs 2x, GTAO 3x.
// Define to accumulate a bent normal in the GTAO evaluator (extra sin/cos per slice). RTAO always has one.
//#define LILSSRT_AO_BENT_NORMAL

#if defined(LILSSRT_AO_RTAO)
    #define LILSSRT_AO_ANY
#endif

// The fur geometry shader builds a new surface and does not forward custom
// vertex payloads. Evaluate AO at the emitted shell fragment instead.
#if defined(LIL_FUR) && defined(LILSSRT_AO_ANY)
    #undef LILSSRT_VERTEX_ACTIVE
    #undef LIL_CUSTOM_VERT_COPY
    #define LIL_CUSTOM_VERT_COPY
    #undef BEFORE_FOG
    #define BEFORE_FOG ApplySSRTLighting(fd); lilSSRT_ApplyAO(fd, float4(0, 0, 0, length(lilHeadDirection(fd.positionWS))));
#endif

// AO variants compile every evaluation path the material may take and pick one per draw (the *_ONLY keywords
// narrow that at compile time). Tessellated variants are Vertex only.
#if defined(LILSSRT_AO_ANY) && !defined(LILSSRT_AO_TESSELLATION)
    #define LILSSRT_DYNAMIC_ALL_PATHS
#endif
#if defined(LILSSRT_DYNAMIC_ALL_PATHS) && defined(LILSSRT_VERTEX_ACTIVE) && !defined(LIL_OUTLINE)
    #define LILSSRT_ADAPTIVE_ACTIVE
#endif
#if defined(LILSSRT_ADAPTIVE_ACTIVE) || defined(LILSSRT_DYNAMIC_ALL_PATHS)
    #define LILSSRT_QUAD_SHARE_ACTIVE
#endif

//----------------------------------------------------------------------------------------------------------------------
// The blur runs in the fragment stage even when the captured AO comes from vertices.
#if defined(LILSSRT_QUAD_SHARE_ACTIVE) || defined(LILSSRT_VERTEX_ACTIVE)
    #define LILSSRT_DENOISE_QUAD_SHARE
#endif

#if defined(LILSSRT_AO_ANY)
//----------------------------------------------------------------------------------------------------------------------
// Run-time selection. Algorithm, quality and evaluation mode are material values, so one variant serves every
// setting (and every AO menu preset). The rules mirror SSRTMaterialVariants.Sync: keep both in step.
#define LILSSRT_MODE_VERTEX 1
#define LILSSRT_MODE_PIXEL 2
#define LILSSRT_MODE_ADAPTIVE 3
#define LILSSRT_ALGORITHM_RTAO 0
#define LILSSRT_ALGORITHM_GTAO 1
#define LILSSRT_ALGORITHM_PATCH 5

// Sync sets the *_ONLY keywords from the material's own settings (the AO menu from the presets it reaches).
// The constant lets the compiler drop the other evaluators from the variant.
int lilSSRT_DynAlgorithm()
{
#if defined(LILSSRT_DYN_RTAO_ONLY)
    return LILSSRT_ALGORITHM_RTAO;
#elif defined(LILSSRT_DYN_GTAO_ONLY)
    return LILSSRT_ALGORITHM_GTAO;
#elif defined(LILSSRT_DYN_PATCH_ONLY)
    return LILSSRT_ALGORITHM_PATCH;
#endif
    int value = (int)round(LILSSRT_AO_ALGORITHM);
    if(value == LILSSRT_ALGORITHM_PATCH) return value;
    if(value == 4) return LILSSRT_ALGORITHM_RTAO;
    return clamp(value >= 2 ? value - 2 : value, LILSSRT_ALGORITHM_RTAO, LILSSRT_ALGORITHM_GTAO);
}
bool lilSSRT_DynRTAO() { return lilSSRT_DynAlgorithm() == LILSSRT_ALGORITHM_RTAO; }
bool lilSSRT_DynGTAO() { return lilSSRT_DynAlgorithm() == LILSSRT_ALGORITHM_GTAO; }
bool lilSSRT_DynPatch() { return lilSSRT_DynAlgorithm() == LILSSRT_ALGORITHM_PATCH; }
int lilSSRT_DynQuality() { return clamp((int)round(LILSSRT_AO_QUALITY), 0, 4); }
// _LilSSRTAODynSupport: -1 pixel only, 0 vertex or pixel, 1 the same (transparent shaders that could run
// Adaptive), 2 Adaptive from Medium to Very High.
// The evaluation mode follows the quality (there is no evaluation setting). Patch calibrates its strength
// against the mode its quality would run.
int lilSSRT_DynResolveReference()
{
    if(_LilSSRTAODynSupport < -0.5) return LILSSRT_MODE_PIXEL;
    int quality = lilSSRT_DynQuality();
    if(quality == 4) return LILSSRT_MODE_PIXEL;
    if(quality == 0) return LILSSRT_MODE_VERTEX;
    if(_LilSSRTAODynSupport > 1.5) return LILSSRT_MODE_ADAPTIVE;
    return quality <= 2 ? LILSSRT_MODE_VERTEX : LILSSRT_MODE_PIXEL;
}

int lilSSRT_DynReference()
{
#if defined(LILSSRT_AO_TESSELLATION)
    return LILSSRT_MODE_VERTEX; // Only Vertex evaluation tessellates.
#elif !defined(LILSSRT_VERTEX_ACTIVE)
    return LILSSRT_MODE_PIXEL;
#else
    return lilSSRT_DynResolveReference();
#endif
}

int lilSSRT_DynMode()
{
#if defined(LILSSRT_AO_TESSELLATION) || defined(LILSSRT_DYN_VERTEX_ONLY) && defined(LILSSRT_VERTEX_ACTIVE)
    return LILSSRT_MODE_VERTEX;
#elif defined(LILSSRT_DYN_ADAPTIVE_ONLY) && defined(LILSSRT_ADAPTIVE_ACTIVE)
    return LILSSRT_MODE_ADAPTIVE;
#else
    return lilSSRT_DynPatch() ? LILSSRT_MODE_PIXEL : lilSSRT_DynReference();
#endif
}

// True while the fragment stage receives a vertex AO payload (Vertex or Adaptive).
bool lilSSRT_DynVertex() { return lilSSRT_DynMode() != LILSSRT_MODE_PIXEL; }

int lilSSRT_DynShaderQuality()
{
    int quality = lilSSRT_DynQuality();
    int mode = lilSSRT_DynMode();
    if(mode == LILSSRT_MODE_ADAPTIVE && quality == 2) return 1;
    if(mode == LILSSRT_MODE_VERTEX && quality < 2) return quality == 0 ? 1 : 2;
    return quality;
}

bool lilSSRT_DynShared() { return lilSSRT_DynMode() == LILSSRT_MODE_PIXEL && lilSSRT_DynShaderQuality() != 4; }
bool lilSSRT_DynPixelHigh() { return lilSSRT_DynMode() == LILSSRT_MODE_PIXEL && lilSSRT_DynShaderQuality() == 2; }
bool lilSSRT_DynTwoPhase() { return (int)round(_LilSSRTAOVertexTwoPhase) != 0 && lilSSRT_DynShaderQuality() != 0; }
int lilSSRT_DynAdaptiveSteps()
{
    int quality = lilSSRT_DynShaderQuality();
    // Three steps march the outer three of a four-step schedule (see lilSSRT_DynEvaluate).
    return quality == 3 ? 8 : quality == 4 ? 4 : 3;
}
bool lilSSRT_DynAdaptiveHigh() { return lilSSRT_DynShaderQuality() != 3; }
bool lilSSRT_DynDepthPrime() { return lilSSRT_DynRTAO() && lilSSRT_DynMode() != LILSSRT_MODE_VERTEX; }

// Sample budgets per quality. Depth fetches per pixel / vertex: GTAO = slices * 2 * steps, RTAO = rays * steps.
// Quad-shared pixel budgets are per lane; the 2x2 quad evaluates 4x as many directions. Unshared (vertex)
// budgets favour more directions over more steps: a vertex value is interpolated across whole triangles,
// so angular coverage matters more than radial resolution.
uint lilSSRT_DynRayCount()
{
    static const uint sharedCounts[5] = { 2, 2, 4, 4, 8 };
    static const uint singleCounts[5] = { 4, 4, 6, 8, 8 };
    int quality = lilSSRT_DynShaderQuality();
    return lilSSRT_DynShared() ? sharedCounts[quality] : singleCounts[quality];
}
int lilSSRT_DynStepCount()
{
    static const int sharedCounts[5] = { 4, 6, 4, 8, 12 };
    static const int singleCounts[5] = { 3, 4, 4, 4, 12 };
    int quality = lilSSRT_DynShaderQuality();
    return lilSSRT_DynShared() ? sharedCounts[quality] : singleCounts[quality];
}
int lilSSRT_DynSliceCount()
{
    static const int sharedCounts[5] = { 1, 1, 2, 2, 4 };
    static const int singleCounts[5] = { 2, 2, 3, 4, 4 };
    int quality = lilSSRT_DynShaderQuality();
    return lilSSRT_DynShared() ? sharedCounts[quality] : singleCounts[quality];
}

#define LILSSRT_QUAD_LANES (lilSSRT_DynShared() ? 4u : 1u)
#define LILSSRT_VERTEX_GAIN (lilSSRT_DynGTAO() ? 3.0 : 2.0)
#endif // LILSSRT_AO_ANY

bool lilSSRT_IsEnabled(float value)
{
    return (int)round(value) != 0;
}

int lilSSRT_EnumValue(float value, int maximumValue, int fallbackValue)
{
    int enumValue = (int)round(value);
    return enumValue >= 0 && enumValue <= maximumValue ? enumValue : fallbackValue;
}

float lilSSRT_SafeDenominator(float value)
{
    if(abs(value) >= LILSSRT_EPSILON) return value;
    return value < 0.0 ? -LILSSRT_EPSILON : LILSSRT_EPSILON;
}

#if defined(UNITY_PASS_SHADOWCASTER) || defined(UNITY_PASS_META) || defined(LIL_PASS_SHADOWCASTER_INCLUDED) || defined(LIL_PASS_META_INCLUDED) || defined(SHADER_API_MOBILE)

void ApplySSRTLighting(inout lilFragData fd)
{
}

void lilSSRT_ApplyAO(inout lilFragData fd, float4 ssrtData)
{
}

#else

#if defined(LILSSRT_AO_ANY)

// The evaluation path of the current draw.
#define lilSSRT_DefaultVertex lilSSRT_DynVertex()
#define lilSSRT_DefaultPixelHigh lilSSRT_DynPixelHigh()

//----------------------------------------------------------------------------------------------------------------------
// Depth texture / screen coordinate helpers (stereo instanced arrays, double-wide single pass, reversed-Z).

bool lilSSRT_HasDepthTexture()
{
#if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED)
    uint width;
    uint height;
    uint layers;
    _CameraDepthTexture.GetDimensions(width, height, layers);
#else
    uint width;
    uint height;
    _CameraDepthTexture.GetDimensions(width, height);
#endif
    return width > 16 && height > 16;
}

uint lilSSRT_CurrentStereoEyeIndex()
{
#if defined(USING_STEREO_MATRICES)
    return unity_StereoEyeIndex;
#else
    return 0u;
#endif
}

float4 lilSSRT_StereoScaleOffset()
{
#if defined(UNITY_SINGLE_PASS_STEREO)
    return unity_StereoScaleOffset[lilSSRT_CurrentStereoEyeIndex()];
#else
    return float4(1.0, 1.0, 0.0, 0.0);
#endif
}

float2 lilSSRT_GetEyeScreenSize()
{
    return max(LIL_SCREENPARAMS.xy, float2(1.0, 1.0));
}

float2 lilSSRT_GetPackedScreenSize()
{
    return lilSSRT_GetEyeScreenSize() / max(lilSSRT_StereoScaleOffset().xy, LILSSRT_EPSILON);
}

float2 lilSSRT_GetScreenUV(lilFragData fd)
{
    float4 stereo = lilSSRT_StereoScaleOffset();
    float2 packedUV = fd.positionCS.xy / lilSSRT_GetPackedScreenSize();
    return saturate((packedUV - stereo.zw) / max(stereo.xy, LILSSRT_EPSILON));
}

float lilSSRT_LinearizeDepth(float rawDepth, float2 eyeUV)
{
    // lilToon linearizes against the current eye's local coordinates.
    return LIL_TO_LINEARDEPTH(rawDepth, saturate(eyeUV) * LIL_SCREENPARAMS.xy);
}

float lilSSRT_SampleLinearDepthUV(float2 eyeUV)
{
    // Return to the screen-pixel coordinates expected by lilToon's depth
    // helper, which selects the current eye and handles the projection flip.
    float2 halfTexel = 0.5 / lilSSRT_GetEyeScreenSize();
    float2 sampleUV = clamp(eyeUV, halfTexel, 1.0 - halfTexel);
    float4 stereo = lilSSRT_StereoScaleOffset();
    float2 positionCS = (sampleUV * stereo.xy + stereo.zw) * lilSSRT_GetPackedScreenSize();
    return lilSSRT_LinearizeDepth(LIL_GET_DEPTH_TEX_CS(positionCS), sampleUV);
}

//----------------------------------------------------------------------------------------------------------------------
// View-space reconstruction. Uses rows 0/1 of the projection matrix (asymmetric VR eyes carry their offset in
// _m02/_m12, flipped render-texture projections carry the sign in _m11). Oblique mirror projections only change
// row 2, which lilLinearEyeDepth already handles. eyeUV follows the SV_Position convention, so under
// UNITY_UV_STARTS_AT_TOP y is flipped exactly like lilLinearEyeDepth(z, positionCS) does.

float3 lilSSRT_ViewPosFromEyeUV(float2 eyeUV, float linearDepth)
{
    float2 ndc = eyeUV * 2.0 - 1.0;
#if UNITY_UV_STARTS_AT_TOP
    ndc.y = -ndc.y;
#endif
    float3 positionVS;
    positionVS.x = (ndc.x + UNITY_MATRIX_P._m02) * linearDepth / UNITY_MATRIX_P._m00;
    positionVS.y = (ndc.y + UNITY_MATRIX_P._m12) * linearDepth / UNITY_MATRIX_P._m11;
    positionVS.z = -linearDepth;
    return positionVS;
}

// Exact inverse of lilSSRT_ViewPosFromEyeUV. Points at or behind the eye map far outside [0,1].
float2 lilSSRT_EyeUVFromViewPos(float3 positionVS)
{
    float invDepth = rcp(max(-positionVS.z, LILSSRT_EPSILON));
    float2 ndc = float2(
        positionVS.x * UNITY_MATRIX_P._m00 * invDepth - UNITY_MATRIX_P._m02,
        positionVS.y * UNITY_MATRIX_P._m11 * invDepth - UNITY_MATRIX_P._m12);
#if UNITY_UV_STARTS_AT_TOP
    ndc.y = -ndc.y;
#endif
    return ndc * 0.5 + 0.5;
}

// Physical projection: a world-space radius covers focal * 0.5 * height / depth pixels.
float lilSSRT_AOFocal()
{
    return abs(UNITY_MATRIX_P._m11);
}

float lilSSRT_PixelsPerUnit(float2 eyeScreenSize, float linearDepth)
{
    return lilSSRT_AOFocal() * 0.5 * eyeScreenSize.y / max(linearDepth, LILSSRT_EPSILON);
}

bool lilSSRT_UsesDistanceFade()
{
    return _LilSSRTAODistanceFadeMax > _LilSSRTAODistanceFadeMin;
}

float3 lilSSRT_NormalWStoVS(float3 normalWS)
{
#if defined(USING_STEREO_MATRICES)
    return mul((float3x3)unity_StereoMatrixV[lilSSRT_CurrentStereoEyeIndex()], normalWS);
#else
    return mul((float3x3)UNITY_MATRIX_V, normalWS);
#endif
}

// A continuous noise field in mesh UVs. Adjacent frequency levels crossfade
// as a texel footprint grows, so zooming never enlarges a fixed noise tile.
float2 lilSSRT_CellNoise(int2 cell)
{
    uint h = asuint(cell.x) * 0x1f1f1f1fu + asuint(cell.y) * 0x6c8e9cf5u;
    h ^= h >> 16;
    h *= 0x7feb352du;
    h ^= h >> 15;
    return float2(h & 65535u, h >> 16) / 65535.0 - 0.5;
}

float2 lilSSRT_SurfaceNoise(float2 uv)
{
    int2 cell = (int2)floor(uv);
    float2 t = frac(uv);
    t = t * t * (3.0 - 2.0 * t);
    return lerp(lerp(lilSSRT_CellNoise(cell), lilSSRT_CellNoise(cell + int2(1,0)), t.x),
                lerp(lilSSRT_CellNoise(cell + int2(0,1)), lilSSRT_CellNoise(cell + int2(1,1)), t.x), t.y);
}

float2 lilSSRT_PixelJitter(float2 meshUV, float2 positionCS)
{
    if (_LilSSRTAOSampleJitter <= 0.0) return 0.0;
    float2 dx = ddx_fine(meshUV);
    float2 dy = ddy_fine(meshUV);
    // Give all four lanes a common phase so their ray fan keeps its angular spacing.
    float2 toCenter = 0.5 - float2((uint2)positionCS & 1u);
    meshUV += dx * toCenter.x + dy * toCenter.y;
    float2 footprint = abs(dx) + abs(dy);
    float level = clamp(-log2(max(max(footprint.x, footprint.y) * 2.0, 1e-7)), 0.0, 20.0);
    float2 uv = meshUV * exp2(floor(level));
    return lerp(lilSSRT_SurfaceNoise(uv), lilSSRT_SurfaceNoise(uv * 2.0), frac(level)) * _LilSSRTAOSampleJitter;
}

float3 lilSSRT_AONormal(lilFragData fd)
{
    return normalize(lilSSRT_NormalWStoVS(fd.N));
}

void lilSSRT_BuildOrthonormalBasis(float3 normal, out float3 tangent, out float3 bitangent)
{
    float3 helperAxis = lerp(float3(0.0, 1.0, 0.0), float3(1.0, 0.0, 0.0), step(0.999, abs(normal.y)));
    tangent = normalize(cross(helperAxis, normal));
    bitangent = normalize(cross(normal, tangent));
}

// One renderer can use several materials with different authored values.
// Zero offset leaves each material at its own center; +/-1 reach the inspector limits.
float lilSSRT_MenuValue(float authored, float offset, float lower, float upper)
{
    return authored + offset * (offset < 0.0 ? authored - lower : upper - authored);
}

float lilSSRT_OverallStrength()
{
    if(_LilSSRTAOMenuOff > 0.5) return 0.0;
    return lilSSRT_MenuValue(_LilSSRTAOStrength, _LilSSRTAOMenuStrength, 0.0, 5.0);
}

float lilSSRT_OverallRadiusScale()
{
    float radius = lilSSRT_MenuValue(_LilSSRTAORadius, _LilSSRTAOMenuRadius, 0.001, 0.04);
    return max(radius, LILSSRT_EPSILON) / 0.005;
}

float lilSSRT_ScaledMSAORadius(float localRadius)
{
    return max(localRadius * lilSSRT_OverallRadiusScale(), LILSSRT_EPSILON);
}

// Effective world-space radii (near, mid, far).
float3 lilSSRT_EffectiveRadii()
{
    return float3(
        lilSSRT_ScaledMSAORadius(_LilSSRTAONearRadius),
        lilSSRT_ScaledMSAORadius(_LilSSRTAOSecondaryRadius),
        lilSSRT_ScaledMSAORadius(_LilSSRTAOTertiaryRadius));
}

// Classify a blocker before combining samples. Widening a search changes its
// outer falloff without moving the start of the next band past existing hits.
float2 lilSSRT_InvBandEntryRadii(float3 radii)
{
    // Each ramp follows its own slider below the default and stays inside its band.
    return rcp(min(radii.yz * float2(0.005 / 0.015, 0.015 / 0.04), float2(0.005, 0.015)));
}

float3 lilSSRT_BandEntry(float hitDistance, float2 invBoundary)
{
    float2 entry = smoothstep(0.5, 1.0, hitDistance * invBoundary);
    return float3(1.0, entry);
}

// Brings GTAO and Patch to about RTAO's darkness at the same quality (Low ... Screenshot). Fitted on Milfy's
// mean AO, averaging a face close-up and a full-body view (2026-12-20): the algorithms spread AO
// differently, so GTAO / Patch end slightly lighter on the face and slightly darker on the body.
static const float lilSSRT_GTAOMatch[5] = { 2.15, 2.33, 2.38, 1.55, 1.39 };
static const float lilSSRT_PatchMatch[5] = { 2.22, 2.07, 2.07, 1.27, 1.28 };

float lilSSRT_AOAlgorithmStrengthScaleBase(bool vertex);
float lilSSRT_AOAlgorithmStrengthScale(bool vertex)
{
    float scale = lilSSRT_AOAlgorithmStrengthScaleBase(vertex);
    int quality = lilSSRT_DynQuality();
    if(lilSSRT_DynPatch()) return scale * lilSSRT_PatchMatch[quality];
    if(lilSSRT_DynGTAO()) return scale * lilSSRT_GTAOMatch[quality];
    return scale;
}

float lilSSRT_AOAlgorithmStrengthScaleBase(bool vertex)
{
    // Calibration per algorithm, quality and evaluation path, indexed at run time.
    int quality = lilSSRT_DynShaderQuality();
    float radiusBlend = saturate(lilSSRT_OverallRadiusScale() - 1.0);
    if(lilSSRT_DynPatch())
    {
        int reference = lilSSRT_DynResolveReference();
        if(quality == 4)
        {
            if(reference == 1) return 4.2;
            return reference == 2 ? 2.0 : 0.98;
        }
        // Patch at Low (Vertex reference) read ~4x darker than High; 0.71 matches High's mean AO.
        if(reference == 1) return LILSSRT_AO_QUALITY < 0.5 ? 0.71 : 2.6;
        if(quality == 3) return 1.6;
        if(reference == 2) return quality == 1 ? 1.45 : 1.05;
        return lerp(0.74, 0.84, radiusBlend);
    }
    // RTAO vertex at Low (Medium budget, no Adaptive refinement) read ~3x darker than High and showed its
    // vertex blotches; 0.62 matches High's mean AO on a face close-up.
    if(!lilSSRT_DynGTAO()) return vertex ? (LILSSRT_AO_QUALITY < 0.5 ? 0.62 : 2.0) : 0.62;
    bool adaptive = false;
    #if defined(LILSSRT_ADAPTIVE_ACTIVE)
    adaptive = lilSSRT_DynMode() == LILSSRT_MODE_ADAPTIVE;
    #endif
    if(adaptive)
    {
        if(vertex) return 0.45;
    }
    else if(vertex)
    {
        if(quality == 0) return 1.7;
        if(quality == 4) return lerp(5.0, 3.7, radiusBlend);
        // GTAO vertex at Low read ~4x darker than High; 1.15 (was 2.3) matches High's mean AO.
        return LILSSRT_AO_QUALITY < 0.5 ? 1.15 : lerp(2.95, 2.65, radiusBlend);
    }
    if(quality == 4 && !adaptive) return 0.45;
    if(quality == 3) return lerp(0.38, 0.44, radiusBlend);
    return lerp(0.28, 0.39, radiusBlend);
}

float lilSSRT_AOOcclusionDeadZone(bool vertex)
{
    if(lilSSRT_DynPatch()) return 0.0;
    if(!lilSSRT_DynGTAO()) return LILSSRT_RTAO_DEAD_ZONE;
    return vertex ? LILSSRT_GTAO_VERTEX_DEAD_ZONE : LILSSRT_GTAO_DEAD_ZONE;
}

float lilSSRT_OccluderHeightWeight(float height, float minHeight, float invMinHeight)
{
    // An unset minimum gives full weight even for samples below the tangent plane.
    float weight = saturate(1.0 + (max(height, 0.0) - 2.0 * minHeight) * invMinHeight);
    return weight * weight * (3.0 - 2.0 * weight);
}

float lilSSRT_PixelBudgetStrengthScale(bool pixelHigh)
{
    // Four depth steps tend to find fewer occluders than the previous six.
    if(lilSSRT_DynPatch() || !pixelHigh) return 1.0;
    return lilSSRT_DynGTAO() ? 1.14 : 1.17;
}

float3 lilSSRT_CalibratedSignal(float3 visibility, bool vertex, bool pixelHigh)
{
    return max(0.0, (1.0 - visibility) - lilSSRT_AOOcclusionDeadZone(vertex))
        * (lilSSRT_AOAlgorithmStrengthScale(vertex) * lilSSRT_PixelBudgetStrengthScale(pixelHigh));
}

float lilSSRT_ApplyAOContrast(float occlusion)
{
    occlusion = saturate(occlusion);
#if defined(LILSSRT_AO_RTAO)
    [branch] if(_LilSSRTAOContrast == 1.0) return occlusion;
#endif
    float contrast = saturate(_LilSSRTAOContrast * 0.5) * 2.0;
    float softened = sqrt(occlusion);
    float sharpened = occlusion * occlusion * (3.0 - 2.0 * occlusion);
    float contrasted = contrast < 1.0 ? lerp(softened, occlusion, contrast) : lerp(occlusion, sharpened, contrast - 1.0);
    float lowOcclusionBlend = smoothstep(0.0, 0.05, occlusion);
    return lerp(occlusion, contrasted, lowOcclusionBlend);
}

float lilSSRT_DebugDepthValue(float depth)
{
    float tone = 1.0 - smoothstep(0.05, 2.0, depth);
    tone = pow(saturate(tone), 1.35);
    tone = lerp(0.16, 0.74, tone);
    tone = (tone - 0.45) * 2.1 + 0.45;
    return saturate(tone);
}

float lilSSRT_DebugDepth(float2 eyeUV)
{
    return lilSSRT_DebugDepthValue(lilSSRT_SampleLinearDepthUV(eyeUV));
}

float lilSSRT_ReadMaskFactor(float2 uv)
{
#if defined(LILSSRT_AO_MASK)
    float sampledMask = LIL_SAMPLE_2D(_LilSSRTAOMask, lil_sampler_linear_repeat, uv).r;
    float mask = lilSSRT_IsEnabled(_LilSSRTAOInvertMask) ? 1.0 - sampledMask : sampledMask;
    return lerp(1.0, mask, saturate(_LilSSRTAOMaskStrength));
#else
    return 1.0;
#endif
}

//----------------------------------------------------------------------------------------------------------------------
// Shared evaluator setup

struct LilSSRTAOOutput
{
    float3 visibility;      // per Multi-Scale band (near, mid, far)
    float3 bentNormalVS;    // view space, normalized
    float3 normalVS;        // view-space normal used for the evaluation
    float centerDepth;      // linear eye depth of the evaluated point
    float weight;           // 1 = the depth texture agrees with this fragment (quad-share bilateral weight)
};

struct LilSSRTAOCenter
{
    float2 eyeUV;
    float2 eyeSize;
    float depth;
    float consistency;
    float3 positionVS;
    float3 normalVS;           // shading normal (normal map included): drives the sample distribution
    float3 geometricNormalVS;  // triangle normal: decides what counts as "above the surface"
    float pixelsPerUnit;
};

// Normal of the depth-buffer surface around a point, from four neighbouring depth samples. On each axis the
// neighbour closer in depth to the centre is used so creases and silhouettes do not smear the normal. Used by
// the vertex path, which has no screen-space derivatives. Returns zero when both neighbours on an axis lie
// on another surface (silhouette), so the caller falls back to the shading normal. Unnormalized.
float3 lilSSRT_DepthNormalVS(float2 eyeUV, float2 eyeSize, float3 positionVS, float centerDepth)
{
    float2 px = 1.5 / eyeSize;
    float2 uvL = saturate(eyeUV - float2(px.x, 0.0));
    float2 uvR = saturate(eyeUV + float2(px.x, 0.0));
    float2 uvD = saturate(eyeUV - float2(0.0, px.y));
    float2 uvU = saturate(eyeUV + float2(0.0, px.y));
    float dL = lilSSRT_SampleLinearDepthUV(uvL);
    float dR = lilSSRT_SampleLinearDepthUV(uvR);
    float dD = lilSSRT_SampleLinearDepthUV(uvD);
    float dU = lilSSRT_SampleLinearDepthUV(uvU);
    float tolerance = centerDepth * 0.01 + 0.005;
    float eL = abs(dL - centerDepth);
    float eR = abs(dR - centerDepth);
    float eD = abs(dD - centerDepth);
    float eU = abs(dU - centerDepth);
    if(min(eL, eR) > tolerance || min(eD, eU) > tolerance) return float3(0.0, 0.0, 0.0);
    float3 dx = eL < eR
        ? positionVS - lilSSRT_ViewPosFromEyeUV(uvL, dL)
        : lilSSRT_ViewPosFromEyeUV(uvR, dR) - positionVS;
    float3 dy = eD < eU
        ? positionVS - lilSSRT_ViewPosFromEyeUV(uvD, dD)
        : lilSSRT_ViewPosFromEyeUV(uvU, dU) - positionVS;
    return cross(dx, dy);
}

// Centre depth: use the depth texture when it agrees with the fragment (opaque surfaces; same source as the
// samples, so no self-occlusion bias), otherwise the fragment's own depth (transparent surfaces, outlines,
// helper lanes outside the triangle). The agreement doubles as the quad-share weight.
// geometricNormalVS may be unnormalized or zero. Zero means "unknown" (vertex path without tessellation):
// the normal is then reconstructed from the depth texture, and only if that fails too does the shading
// normal serve as the geometric one. The result is oriented towards the camera.
LilSSRTAOCenter lilSSRT_ResolveCenter(lilFragData fd, float3 geometricNormalVS, bool vertex)
{
    LilSSRTAOCenter c;
    c.eyeUV = lilSSRT_GetScreenUV(fd);
    c.eyeSize = lilSSRT_GetEyeScreenSize();
    float fragDepth = lilSSRT_LinearizeDepth(fd.positionCS.z, c.eyeUV);
    float texDepth = lilSSRT_SampleLinearDepthUV(c.eyeUV);
#if LIL_RENDER == 2
    // Transparent surfaces are never in the depth texture.
    c.consistency = 0.0;
    c.depth = fragDepth;
#else
    // With MSAA, a partially covered pixel gets the fragment depth of its own triangle extrapolated to the
    // pixel centre, while the depth texture holds the neighbouring triangle there. On surfaces seen at a
    // grazing angle most triangles are slivers, so most pixels are like this and a millimetre-level
    // agreement test fails everywhere. Any agreement within a few centimetres therefore means "this is
    // the surface in the depth texture"; the depth texture value is then the centre, so the centre and
    // the samples come from one consistent surface. Larger differences mean another object (silhouette
    // helper lanes, outlines drawn behind another mesh) and keep the fragment's own depth.
    float agreement = max(0.02, fragDepth * 0.02);
    bool onDepthSurface = abs(texDepth - fragDepth) < agreement;
    c.consistency = onDepthSurface ? 1.0 : 0.0;
    // Vertex positions have exact clip depth, which stays stable as depth texels shift.
    c.depth = !vertex && onDepthSurface ? texDepth : fragDepth;
#endif
    c.positionVS = lilSSRT_ViewPosFromEyeUV(c.eyeUV, c.depth);
    c.normalVS = lilSSRT_AONormal(fd);
    // The incoming vector is an unnormalized cross product (pixel-sized derivatives or triangle edges),
    // so its length can be ~1e-8; only a true zero vector means "unknown".
    float geometricLength = length(geometricNormalVS);
    if(geometricLength <= 1e-18 && c.consistency > 0.5)
    {
        geometricNormalVS = lilSSRT_DepthNormalVS(c.eyeUV, c.eyeSize, c.positionVS, c.depth);
        geometricLength = length(geometricNormalVS);
    }
    if(geometricLength > 1e-18)
    {
        float3 ng = geometricNormalVS / geometricLength;
        c.geometricNormalVS = dot(ng, -c.positionVS) < 0.0 ? -ng : ng;
    }
    else
    {
        c.geometricNormalVS = c.normalVS;
    }
    c.pixelsPerUnit = lilSSRT_PixelsPerUnit(c.eyeSize, c.depth);
    return c;
}

// Moller-Hughes rotation taking `from` onto `to` (both unit length).
float3x3 lilSSRT_RotFromToMatrix(float3 from, float3 to)
{
    float e = dot(from, to);
    if(abs(e) > 1.0 - 0.0003) return float3x3(1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0);
    float3 v = cross(from, to);
    float h = 1.0 / (1.0 + e);
    float hvx = h * v.x;
    float hvz = h * v.z;
    float hvxy = hvx * v.y;
    float hvxz = hvx * v.z;
    float hvyz = hvz * v.y;
    return float3x3(
        e + hvx * v.x, hvxy - v.z,    hvxz + v.y,
        hvxy + v.z,    e + h * v.y * v.y, hvyz - v.x,
        hvxz - v.y,    hvyz + v.x,    e + hvz * v.z);
}

//----------------------------------------------------------------------------------------------------------------------
// GTAO (XeGTAO algorithm 1)

// The shared constants hold the RTAO values; GTAO has its own.
#undef LILSSRT_VERTEX_MIN_OCCLUDER
#undef LILSSRT_VERTEX_MIN_OCCLUDER_FADE
#undef LILSSRT_VERTEX_SOFTNESS
#define LILSSRT_VERTEX_MIN_OCCLUDER 0.10
#define LILSSRT_VERTEX_MIN_OCCLUDER_FADE 0.32
#define LILSSRT_VERTEX_SOFTNESS 0.85
LilSSRTAOOutput lilSSRT_EvaluateGTAOEx(lilFragData fd, float2 phase, uint quadIndex, float3 geometricNormalVS,
    bool vertex, bool pixelHigh, int sliceCount, int stepCount, float laneCount)
{

    LilSSRTAOCenter c = lilSSRT_ResolveCenter(fd, geometricNormalVS, vertex);
    float directionNoise = phase.x;
    float stepNoise = phase.y;

    float3 P = c.positionVS;
    float3 V = normalize(-P);
    // RTAO can hit anywhere within the depth sample's thickness. Use the distance
    // to that interval for range attenuation and the visible surface for the horizon.
    // Limit the interval at vertices because each hit is interpolated across a triangle.
    float depthThickness = max(_LilSSRTSSRTAOThickness, LILSSRT_EPSILON) * (vertex ? 0.5 : 1.0);
    // Integrate pixel visibility around the shading normal. Test sample heights against the
    // actual depth plane below, so tilting the shading normal cannot turn that plane into a blocker.
    float3 Ng = c.geometricNormalVS;
    float3 N = vertex ? Ng : c.normalVS;
    if(dot(N, V) < 0.0) N = -N;
    float planeTolerance = max(c.depth * 0.0001, 0.5 / max(c.pixelsPerUnit, LILSSRT_EPSILON));
    float minOccluderHeight = _LilSSRTAOMinOccluderHeight;
    float invMinOccluderHeight = rcp(max(minOccluderHeight, LILSSRT_EPSILON));

    float3 radii = lilSSRT_EffectiveRadii();
    float searchRadius = max(radii.x, max(radii.y, radii.z));
    float radiusPx = searchRadius * c.pixelsPerUnit;
    float contactPx = min(searchRadius, LILSSRT_CONTACT_SEARCH_RADIUS) * c.pixelsPerUnit;
    float3 guardRadius = min(radii, float3(0.005, 0.015, LILSSRT_CONTACT_SEARCH_RADIUS));
    float2 invBoundary = lilSSRT_InvBandEntryRadii(radii);

    // XeGTAO distance falloff, one per Multi-Scale band, applied to the same samples.
    // Vertex evaluation fades across the full radius for more stable interpolation.
    float3 falloffRange = radii * (vertex ? 1.0 : 0.615);
    float3 falloffFrom = radii - falloffRange;
    float3 falloffMul = -1.0 / falloffRange;
    float3 falloffAdd = falloffFrom / falloffRange + 1.0;

    float3 visibility = 0.0;
    float3 bentNormal = 0.0;

    [loop]
    for(int slice = 0; slice < sliceCount; slice++)
    {
        // Lane k of a quad takes slices k, k+4, k+8, ... of one uniformly spaced fan.
        float fanSize = (float)sliceCount * laneCount;
        float sliceK = ((float)slice * laneCount + (float)quadIndex + directionNoise) / fanSize;
        float phi = sliceK * LILSSRT_PI;
        float2 omega;
        sincos(phi, omega.y, omega.x);

        // The view-space slice direction comes from the same reconstruction the samples use, so it is
        // self-consistent under any flip, mirror or asymmetric eye.
        float3 directionVec = normalize(lilSSRT_ViewPosFromEyeUV(c.eyeUV + omega / c.eyeSize, c.depth) - P);
        float3 orthoDirectionVec = directionVec - dot(directionVec, V) * V;
        float3 axisVec = normalize(cross(orthoDirectionVec, V));
        float3 projectedNormalVec = N - axisVec * dot(N, axisVec);
        float signNorm = sign(dot(orthoDirectionVec, projectedNormalVec));
        float projectedNormalVecLength = length(projectedNormalVec);
        float cosNorm = saturate(dot(projectedNormalVec, V) / max(projectedNormalVecLength, LILSSRT_EPSILON));
        float n = signNorm * acos(cosNorm);

        float lowHorizonCos0 = cos(n + LILSSRT_HALF_PI);
        float lowHorizonCos1 = cos(n - LILSSRT_HALF_PI);
        float3 horizonCos0 = lowHorizonCos0.xxx;
        float3 horizonCos1 = lowHorizonCos1.xxx;
        float3 horizonSum0 = 0.0;
        float3 horizonSum1 = 0.0;
        // Spread the radial phases across directions even when a pixel uses only its own samples.
        float sliceStepNoise = vertex ? stepNoise : frac(stepNoise + (float)slice * 0.61803399);

        [loop]
        for(int stepIndex = 0; stepIndex < stepCount; stepIndex++)
        {
            float s = ((float)stepIndex + sliceStepNoise) / (float)stepCount;
            // Keep contact and mid-distance taps when extending the outer stratum.
            float spanPx = stepIndex == stepCount - 1 ? radiusPx : contactPx;
            float2 offsetPx = round((min(LILSSRT_MIN_STEP_PX, radiusPx) + s * s * spanPx) * omega);
            float2 uv0 = c.eyeUV + offsetPx / c.eyeSize;
            float2 uv1 = c.eyeUV - offsetPx / c.eyeSize;
            // Keep the ray schedule fixed for quad sharing.
            float valid0 = (all(uv0 >= 0.0) && all(uv0 <= 1.0)) ? 1.0 : 0.0;
            float valid1 = (all(uv1 >= 0.0) && all(uv1 <= 1.0)) ? 1.0 : 0.0;

            float d0 = lilSSRT_SampleLinearDepthUV(saturate(uv0));
            float d1 = lilSSRT_SampleLinearDepthUV(saturate(uv1));
            float3 delta0 = lilSSRT_ViewPosFromEyeUV(saturate(uv0), d0) - P;
            float3 delta1 = lilSSRT_ViewPosFromEyeUV(saturate(uv1), d1) - P;
            float dist0 = max(length(delta0), LILSSRT_EPSILON);
            float dist1 = max(length(delta1), LILSSRT_EPSILON);
            float shc0 = dot(delta0 / dist0, V);
            float shc1 = dot(delta1 / dist1, V);

            float reach0 = length(delta0 - V * clamp(dot(delta0, V), 0.0, depthThickness));
            float reach1 = length(delta1 - V * clamp(dot(delta1, V), 0.0, depthThickness));
            float3 w0 = saturate(reach0 * falloffMul + falloffAdd) * valid0;
            float3 w1 = saturate(reach1 * falloffMul + falloffAdd) * valid1;
            w0 *= lilSSRT_BandEntry(reach0, invBoundary);
            w1 *= lilSSRT_BandEntry(reach1, invBoundary);
            float height0 = dot(delta0, Ng);
            float height1 = dot(delta1, Ng);
            if(!vertex)
            {
                w0 *= smoothstep(0.0, planeTolerance, height0);
                w1 *= smoothstep(0.0, planeTolerance, height1);
            }
            w0 *= lilSSRT_OccluderHeightWeight(height0, minOccluderHeight, invMinOccluderHeight);
            w1 *= lilSSRT_OccluderHeightWeight(height1, minOccluderHeight, invMinOccluderHeight);
            if(pixelHigh)
            {
                // Give the falloff zero slope at the search radius.
                w0 *= saturate(3.0 * w0);
                w1 *= saturate(3.0 * w1);
            }
            if(vertex)
            {
                w0 *= smoothstep(LILSSRT_VERTEX_MIN_OCCLUDER * guardRadius, LILSSRT_VERTEX_MIN_OCCLUDER_FADE * guardRadius, height0.xxx);
                w1 *= smoothstep(LILSSRT_VERTEX_MIN_OCCLUDER * guardRadius, LILSSRT_VERTEX_MIN_OCCLUDER_FADE * guardRadius, height1.xxx);
            }
            float3 shcb0 = lerp(lowHorizonCos0.xxx, shc0.xxx, w0);
            float3 shcb1 = lerp(lowHorizonCos1.xxx, shc1.xxx, w1);

            // Thin occluder compensation: a sample below the current horizon pulls it down a little.
            // Weighted by the band falloff so samples outside a band never erode that band's horizon.
            float3 newH0 = max(horizonCos0, shcb0);
            float3 newH1 = max(horizonCos1, shcb1);
            float3 thin0 = LILSSRT_GTAO_THIN_OCCLUDER * w0;
            float3 thin1 = LILSSRT_GTAO_THIN_OCCLUDER * w1;
            horizonCos0 = (horizonCos0 > shcb0) ? lerp(newH0, shcb0, thin0) : newH0;
            horizonCos1 = (horizonCos1 > shcb1) ? lerp(newH1, shcb1, thin1) : newH1;
            if(vertex)
            {
                horizonSum0 += shcb0;
                horizonSum1 += shcb1;
            }
        }
        if(vertex)
        {
            horizonCos0 = lerp(horizonCos0, max(horizonSum0 / (float)stepCount, lowHorizonCos0.xxx), LILSSRT_VERTEX_SOFTNESS);
            horizonCos1 = lerp(horizonCos1, max(horizonSum1 / (float)stepCount, lowHorizonCos1.xxx), LILSSRT_VERTEX_SOFTNESS);
        }

        // Angles are signed towards +omega (side 0), the same side n is positive on, so the unoccluded
        // tangent bounds are n + pi/2 for side 0 and n - pi/2 for side 1.
        float3 h0 = n + clamp( acos(horizonCos0) - n, -LILSSRT_HALF_PI, LILSSRT_HALF_PI);
        float3 h1 = n + clamp(-acos(horizonCos1) - n, -LILSSRT_HALF_PI, LILSSRT_HALF_PI);
        float3 iarc0 = (cosNorm + 2.0 * h0 * sin(n) - cos(2.0 * h0 - n)) * 0.25;
        float3 iarc1 = (cosNorm + 2.0 * h1 * sin(n) - cos(2.0 * h1 - n)) * 0.25;
        // Each slice is normalised by its own unoccluded integral (cos n + n sin n, never below 1) instead of
        // being weighted by the projected normal. The XeGTAO weighting only sums to 1 over a dense fan: with
        // one or two slices per pixel a tilted flat surface integrates above 1 on the slices along the tilt
        // and below 1 on the others, and the clamp turns that into a dark bias that grows with the grazing
        // angle. The normalised slice is exactly 1 on an unoccluded surface whatever its tilt.
        visibility += (iarc0 + iarc1) / (cosNorm + n * sin(n));

#if defined(LILSSRT_AO_BENT_NORMAL)
        float bh0 = h0.x;
        float bh1 = h1.x;
        float t0 = (6.0 * sin(bh0 - n) - sin(3.0 * bh0 - n) + 6.0 * sin(bh1 - n) - sin(3.0 * bh1 - n)
                  + 16.0 * sin(n) - 3.0 * (sin(bh0 + n) + sin(bh1 + n))) / 12.0;
        float t1 = (-cos(3.0 * bh0 - n) - cos(3.0 * bh1 - n) + 8.0 * cos(n) - 3.0 * (cos(bh0 + n) + cos(bh1 + n))) / 12.0;
        // Unity view space looks down -Z, so "toward the camera" is +Z.
        float3 localBent = float3(directionVec.xy * t0, t1);
        bentNormal += mul(lilSSRT_RotFromToMatrix(float3(0.0, 0.0, 1.0), V), localBent) * projectedNormalVecLength;
#endif
    }

    LilSSRTAOOutput o;
    visibility = saturate(visibility / (float)sliceCount);
    // Bands narrower than a few pixels fade out instead of turning into noise.
    float3 radiusFade = smoothstep(1.0, 3.0, radii * c.pixelsPerUnit);
    o.visibility = lerp(1.0.xxx, visibility, radiusFade);
#if defined(LILSSRT_AO_BENT_NORMAL)
    o.bentNormalVS = normalize(bentNormal + N * LILSSRT_EPSILON);
#else
    o.bentNormalVS = N;
#endif
    o.normalVS = N;
    o.centerDepth = c.depth;
    o.weight = c.consistency;
    return o;
}
#undef LILSSRT_VERTEX_MIN_OCCLUDER
#undef LILSSRT_VERTEX_MIN_OCCLUDER_FADE
#undef LILSSRT_VERTEX_SOFTNESS
#define LILSSRT_VERTEX_MIN_OCCLUDER 0.3
#define LILSSRT_VERTEX_MIN_OCCLUDER_FADE 0.9
#define LILSSRT_VERTEX_SOFTNESS 0.65

//----------------------------------------------------------------------------------------------------------------------
// RTAO (screen-space ray marching)

#if defined(LILSSRT_AO_RTAO)
// Cosine-weighted hemisphere direction from a golden-spiral (Fibonacci) set, Malley's method.
// The elevation stratum is chosen by the ray index alone, so every lane of a quad covers the whole
// hemisphere on its own (a lane that has to fall back to its own rays at a silhouette is then merely
// noisier, not systematically brighter or darker). The sub-position inside the stratum and the azimuth
// are permuted per lane so the four lanes interleave into one stratified set.
float3 lilSSRT_RTAODirection(uint rayIndex, uint rayCount, uint lane, uint laneCount, float rotation, float3 T, float3 B, float3 N)
{
    uint sub = (lane + rayIndex) % laneCount;
    float u = ((float)rayIndex + ((float)sub + 0.5) / (float)laneCount) / (float)rayCount;
    float phi = (float)(rayIndex * laneCount + lane) * LILSSRT_GOLDEN_ANGLE + rotation;
    float r = sqrt(u);
    float sinPhi;
    float cosPhi;
    sincos(phi, sinPhi, cosPhi);
    return normalize(T * (r * cosPhi) + B * (r * sinPhi) + N * sqrt(max(1.0 - u, 0.0)));
}

float lilSSRT_RayStepDistance(int index, float phase, int count, float firstStep, float rayRadius)
{
    float u = ((float)index + phase) / (float)count;
    return lerp(firstStep, max(firstStep, rayRadius), u * u * u);
}

// Budgets are run-time values: the march loops stay loops.
#define LILSSRT_RTAO_LOOP [loop]

#define LILSSRT_RTAO_MARCH lilSSRT_EvaluateRTAOEx
#include "ssrt_rtao_march.hlsl"
#undef LILSSRT_RTAO_MARCH
#if defined(LILSSRT_DYN_RTAO_ONLY)
    // An unrolled copy for the call sites with literal budgets. Materials that can switch algorithm (AO menu)
    // skip it: it would nearly double their compile time for a smaller gain.
    #define LILSSRT_RTAO_UNROLLED
    #undef LILSSRT_RTAO_LOOP
    #define LILSSRT_RTAO_LOOP [unroll]
    #define LILSSRT_RTAO_MARCH lilSSRT_EvaluateRTAOUnrolled
    #include "ssrt_rtao_march.hlsl"
    #undef LILSSRT_RTAO_MARCH
#endif
#undef LILSSRT_RTAO_LOOP
#endif

// Integrate three-point patches over the inner disk and outer annuli. At depth discontinuities,
// evaluate the sampled sectors independently to preserve thin blockers.
LilSSRTAOOutput lilSSRT_EvaluatePatches(LilSSRTAOCenter c, float2 positionCS, uint lane, float2 jitter, bool bentRequested, bool interleaveRings)
{
    float3 radii = lilSSRT_EffectiveRadii();
    float pixelSize = rcp(max(c.pixelsPerUnit, LILSSRT_EPSILON));
    float3 bands = 0.0;
    float3 blockedDirection = 0.0;
    float3 toEye = normalize(-c.positionVS);
    float2 axis;
    sincos((lane + 0.375 + jitter.x) * LILSSRT_HALF_PI, axis.y, axis.x);
    // Two lanes per 2x2 quad sample each ring. Swap the diagonal in adjacent
    // quads so each ring still sees all four orientations in the wide filter.
    uint2 tile = (uint2)positionCS >> 1u;
    int firstRing = interleaveRings ? (int)((lane ^ (lane >> 1u) ^ tile.x ^ tile.y) & 1u) : 0;
    if(firstRing != 0) axis = -axis;
    [unroll]
    for(int patchOffset = 0; patchOffset < 2; patchOffset++)
    {
        [branch] if(patchOffset != 0 && interleaveRings) break;
        float span = (firstRing + patchOffset) == 0 ? radii.x : sqrt(radii.y * radii.z);
        float spanPx = max(1.0, span * c.pixelsPerUnit);
        float3 direction[3], bandWeight[3];
        float depth[3], cosine[3], coverage[3];
        [unroll]
        for(int j = 0; j < 3; j++)
        {
            // Stagger the radii within each sector so a narrow fringe need not
            // intersect two taps, or a particular ring, to cast a contact shadow.
            float radial = 0.28 + 0.23 * (j + jitter.y);
            float2 uv = c.eyeUV + round(axis * radial * spanPx) / c.eyeSize;
            float inside = all(uv > 0.0) && all(uv < 1.0) ? 1.0 : 0.0;
            uv = saturate(uv);
            depth[j] = lilSSRT_SampleLinearDepthUV(uv);
            float3 delta = lilSSRT_ViewPosFromEyeUV(uv, depth[j]) - c.positionVS;
            float invDistance = rsqrt(max(dot(delta, delta), pixelSize * pixelSize));
            direction[j] = delta * invDistance;
            float h = dot(delta, c.geometricNormalVS);
            float minH = _LilSSRTAOMinOccluderHeight;
            float above = smoothstep(0.0, pixelSize, h) * lilSSRT_OccluderHeightWeight(h, minH, rcp(max(minH, LILSSRT_EPSILON)));
            cosine[j] = saturate(dot(direction[j], c.normalVS)) * above * inside;
            float reach = length(delta - toEye * clamp(dot(delta, toEye), 0.0, _LilSSRTSSRTAOThickness));
            float3 falloff = 1.0 - smoothstep(0.5 * radii, radii, reach);
            bandWeight[j] = float3(falloff.x, max(0.0, falloff.y - falloff.x),
                max(0.0, falloff.z - max(falloff.x, falloff.y)));
            // The depth tap represents part of a sector. Limit its contribution
            // as the visible surface moves beyond the sampled disk.
            coverage[j] = saturate(span * invDistance);
            axis = -0.5 * axis + 0.8660254 * float2(-axis.y, axis.x);
        }
        float dz = max(depth[0], max(depth[1], depth[2])) - min(depth[0], min(depth[1], depth[2]));
        float edgeLimit = max(2.0 * pixelSize, min(_LilSSRTSSRTAOThickness, 0.6 * span));
        float connected = 1.0 - smoothstep(edgeLimit, 2.0 * edgeLimit, dz);
        float3 a = direction[0], b = direction[1], e = direction[2];
        float solidAngle = 0.0;
        // The normalized angle is at most one. A fully covered sector, a
        // disconnected patch or a sector below the horizon cannot use this term.
        bool needsArea = any(float3(cosine[0], cosine[1], cosine[2]) *
            (1.0 - float3(coverage[0], coverage[1], coverage[2])) > 0.0);
        [branch] if(connected > 0.0 && needsArea)
            solidAngle = 2.0 * atan2(abs(dot(a, cross(b, e))), max(1e-6, 1.0 + dot(a,b) + dot(b,e) + dot(e,a)));
        [unroll]
        for(int k = 0; k < 3; k++)
        {
            float weight = cosine[k] * lerp(coverage[k], max(coverage[k], solidAngle / LILSSRT_PI), connected) / 3.0;
            bands += weight * bandWeight[k];
            if(bentRequested) blockedDirection += direction[k] * weight;
        }
        axis = -axis;
    }
    // The quad and spatial filter average lanes. Restore the weight of a ring
    // seen by half of them before the usual per-band gain and saturation.
    if(interleaveRings)
    {
        bands *= 2.0;
        blockedDirection *= 2.0;
    }
    LilSSRTAOOutput o;
    // Normalize the overlapping inner sectors separately from the outer annuli.
    // With a narrow disk the thickness allowance overlaps more of the outer sample sectors.
    float narrowDisk = saturate(1.0 - radii.x / max(_LilSSRTSSRTAOThickness, LILSSRT_EPSILON));
    float innerGain = lerp(0.32, 0.53, smoothstep(0.33, 0.67, narrowDisk));
    float outerGain = lerp(0.74, 0.43, smoothstep(0.33, 0.67, narrowDisk));
    o.visibility = 1.0 - saturate(bands * float3(innerGain, outerGain, outerGain));
    o.bentNormalVS = normalize(c.normalVS - blockedDirection);
    o.normalVS = c.normalVS;
    o.centerDepth = c.depth;
    o.weight = c.consistency;
    return o;
}

// One call site per algorithm keeps a single copy of each evaluator in a compiled stage.
// "vertex" is a literal at both callers, so each stage drops the paths it cannot take.
LilSSRTAOOutput lilSSRT_DynEvaluate(lilFragData fd, float2 phase, uint quadIndex, float3 geometricNormalVS,
    bool computeBentNormal, bool fineQuad, bool vertex)
{
    bool adaptive = false;
#if defined(LILSSRT_ADAPTIVE_ACTIVE)
    adaptive = !vertex && lilSSRT_DynMode() == LILSSRT_MODE_ADAPTIVE;
#endif
    bool pixelHigh = !vertex && (adaptive ? lilSSRT_DynAdaptiveHigh() : lilSSRT_DynPixelHigh());
    uint rays = adaptive ? 4u : lilSSRT_DynRayCount();
    int slices = adaptive ? 2 : lilSSRT_DynSliceCount();
    int steps = adaptive ? lilSSRT_DynAdaptiveSteps() : lilSSRT_DynStepCount();
    uint lanes = vertex ? 1u : adaptive ? 4u : LILSSRT_QUAD_LANES;
    // Adaptive's three steps march the outer three of a four-step schedule, on every path (see below).
    int adaptiveSkip = !vertex && adaptive && steps == 3 ? 1 : 0;
    LilSSRTAOOutput result;
    [branch] if(!vertex && lilSSRT_DynPatch())
    {
        LilSSRTAOCenter c = lilSSRT_ResolveCenter(fd, geometricNormalVS, false);
        bool interleaveRings = false;
    #if defined(LILSSRT_FACE_CAPTURE) && defined(LILSSRT_QUAD_SHARE_ACTIVE)
        float surfaceDepth = lilSSRT_LinearizeDepth(fd.positionCS.z, c.eyeUV);
        float depthTolerance = max(0.0005, 1.5 / c.pixelsPerUnit);
        bool onVisibleSurface = c.consistency > 0.5 && abs(c.depth - surfaceDepth) < depthTolerance;
        interleaveRings = lilSSRT_DynShared() && LILSSRT_AO_QUALITY >= 1.5 && _LilSSRTAODenoise >= 1.0 && fineQuad && onVisibleSurface;
    #endif
        result = lilSSRT_EvaluatePatches(c, fd.positionCS.xy, quadIndex, phase - 0.5, computeBentNormal, interleaveRings);
    }
    else
    {
        [branch] if(lilSSRT_DynGTAO())
            result = lilSSRT_EvaluateGTAOEx(fd, phase, quadIndex, geometricNormalVS, vertex, pixelHigh, slices, steps, (float)lanes);
        // Literal budgets for the common pixel paths (Auto Medium/High and pixel High) let the compiler unroll
        // them as in the fixed variants, about 15% faster than the run-time loop that serves the other budgets.
        else
        {
    #if defined(LILSSRT_RTAO_UNROLLED)
            // Adaptive's three steps take the outer three of Pixel High's four-step schedule. Its innermost step
            // lands next to the first-step floor and rarely hits; from the first three, the second step jumped
            // over thin occluders a few pixels away (hair strands beside a narrow forehead gap at close range),
            // which left those gaps without AO. Same cost as before.
            [branch] if(!vertex && adaptive && steps == 3)
                result = lilSSRT_EvaluateRTAOUnrolled(fd, phase, quadIndex, geometricNormalVS, false, false, true, 4u, 3, 4u, 1);
            else
            {
                [branch] if(!vertex && !adaptive && pixelHigh)
                    result = lilSSRT_EvaluateRTAOUnrolled(fd, phase, quadIndex, geometricNormalVS, computeBentNormal, false, true, 4u, 4, 4u, 0);
                else
                    result = lilSSRT_EvaluateRTAOEx(fd, phase, quadIndex, geometricNormalVS, computeBentNormal && !adaptive,
                        vertex, pixelHigh, rays, steps, lanes, adaptiveSkip);
            }
    #else
            result = lilSSRT_EvaluateRTAOEx(fd, phase, quadIndex, geometricNormalVS, computeBentNormal && !adaptive,
                vertex, pixelHigh, rays, steps, lanes, adaptiveSkip);
    #endif
        }
    }
    return result;
}

LilSSRTAOOutput lilSSRT_EvaluateAOEx(lilFragData fd, float2 phase, uint quadIndex, float3 geometricNormalVS, bool computeBentNormal, bool fineQuad)
{
    return lilSSRT_DynEvaluate(fd, phase, quadIndex, geometricNormalVS, computeBentNormal, fineQuad, false);
}

float3 lilSSRT_EvaluateSelectedAO(lilFragData fd, float2 phase, float3 geometricNormalVS)
{
    return lilSSRT_DynEvaluate(fd, phase, 0u, geometricNormalVS, false, false, true).visibility;
}

//----------------------------------------------------------------------------------------------------------------------
// Vertex evaluation

#if defined(LILSSRT_VERTEX_ACTIVE)
#if defined(LILSSRT_AO_TESSELLATION)
    // Per-invocation handoff from domain() (ssrt_tessellation.hlsl) to the LIL_CUSTOM_VERT_COPY macro in
    // vert(): file-scope statics are private to the shader invocation, domain() writes them and then calls
    // vert(), which is inlined into that invocation.
    static float3 lilSSRT_TessAOFaceNormalOS = float3(0.0, 0.0, 0.0);
    float3 lilSSRT_VertexAOFaceNormalOS() { return lilSSRT_TessAOFaceNormalOS; }
#else
    float3 lilSSRT_VertexAOFaceNormalOS() { return float3(0.0, 0.0, 0.0); }
#endif

// Build the same packed pixel position used by the fragment evaluator.
float2 lilSSRT_VertexFragData(float4 positionCS, float3 positionWS, float3 normalWS, out lilFragData fd)
{
#if defined(USING_STEREO_MATRICES)
    positionCS = mul(unity_StereoMatrixVP[lilSSRT_CurrentStereoEyeIndex()], float4(positionWS, 1.0));
#endif
    float4 positionSS = lilTransformCStoSS(positionCS);
    float invScreenW = rcp(lilSSRT_SafeDenominator(positionSS.w));
    float2 positionPixels = positionSS.xy * invScreenW * lilSSRT_GetPackedScreenSize();
    float rawDepth = positionCS.z * rcp(lilSSRT_SafeDenominator(positionCS.w));

    LIL_INITIALIZE_STRUCT(lilFragData, fd);
    fd.positionCS = float4(positionPixels, rawDepth, positionCS.w);
    fd.N = normalize(normalWS);
    return lilSSRT_GetScreenUV(fd);
}

float3 lilSSRT_EvaluateVertexAO(float4 positionCS, float3 positionWS, float3 normalWS, float3 faceNormalWS, float2 meshUV)
{
#if defined(LIL_OUTLINE)
    return 1.0.xxx;
#else
    lilFragData vertexData;
    float2 eyeUV = lilSSRT_VertexFragData(positionCS, positionWS, normalWS, vertexData);

    int debugMode = lilSSRT_EnumValue(_LilSSRTAODebugMode, LILSSRT_DEBUG_ADAPTIVE_PIXEL_WEIGHT, LILSSRT_DEBUG_OFF);
    // These values are transported through ssrtData so the fragment stage can
    // display the exact stereo state and coordinates used by Vertex AO.
    if(debugMode == LILSSRT_DEBUG_VERTEX_EYE) return ((float)lilSSRT_CurrentStereoEyeIndex()).xxx;
    if(debugMode == LILSSRT_DEBUG_VERTEX_SCREEN_UV) return float3(eyeUV, 0.0);

    if(lilSSRT_OverallStrength() <= LILSSRT_EPSILON || !lilSSRT_HasDepthTexture()) return 1.0.xxx;
    [branch] if(!lilSSRT_DynVertex()) return 1.0.xxx;

    float viewDistance = length(lilHeadDirection(positionWS));
    if(lilSSRT_UsesDistanceFade() && viewDistance >= _LilSSRTAODistanceFadeMax) return 1.0.xxx;

    // Triangle normal from the AO tessellation path; zero elsewhere (falls back to the shading normal).
    float3 geometricNormalVS = lilSSRT_NormalWStoVS(faceNormalWS);

    float2 vertexJitter = lilSSRT_CellNoise((int2)floor(meshUV * 65536.0)) * (0.12 * _LilSSRTAOSampleJitter);
    vertexJitter.y = abs(vertexJitter.y);
    // One copy of the evaluator, run once or twice.
    int phaseCount = lilSSRT_DynTwoPhase() ? 2 : 1;
    float3 vertexVisibility = 0.0;
    [loop] for(int phaseIndex = 0; phaseIndex < phaseCount; phaseIndex++)
        vertexVisibility += lilSSRT_EvaluateSelectedAO(vertexData, 0.5 * phaseIndex + vertexJitter, geometricNormalVS);
    vertexVisibility /= (float)phaseCount;
    // The softened vertex estimate reads lighter than the exact one; compensate so both evaluation
    // modes land on the same overall strength.
    return 1.0 - (1.0 - vertexVisibility) * LILSSRT_VERTEX_GAIN;
#endif
}

#endif

//----------------------------------------------------------------------------------------------------------------------
// 2x2 quad sharing

#if defined(LILSSRT_QUAD_SHARE_ACTIVE)
uint lilSSRT_QuadIndex(float2 positionCS)
{
    uint2 pixel = (uint2)positionCS;
    uint2 parity = pixel & 1u;
    return parity.x + parity.y * 2u;
}

// Neighbour rejection: a neighbour lane on another surface (silhouette, crease, helper lane off the mesh)
// must not blend into this pixel.
float lilSSRT_QuadNeighbourWeight(float3 neighbourNormal, float3 normal, float planeOffset, float invPlaneTolerance)
{
    // The neighbour is tested against this lane's tangent plane, not against its depth: a surface seen at a
    // grazing angle steps several millimetres in depth per pixel while remaining one surface.
    float depthWeight = saturate(1.0 - abs(planeOffset) * invPlaneTolerance);
    float normalWeight = saturate((dot(neighbourNormal, normal) - 0.7) / 0.3);
    return depthWeight * normalWeight;
}

// Neighbour recovery. sx / sy point from this lane to its horizontal / vertical neighbour (+1 or -1).
float4 lilSSRT_QuadNeighbourX(float4 v, float sx) { return v + sx * ddx_fine(v); }
float4 lilSSRT_QuadNeighbourY(float4 v, float sy) { return v + sy * ddy_fine(v); }

#endif

// Some drivers execute ddx_fine / ddy_fine with coarse (per-quad) semantics, which silently breaks the
// neighbour recovery for three of the four lanes. Probe it with a value that is nonlinear in x and y:
// only lane (1,1) is 1. Under fine derivatives every lane recovers its neighbours exactly; under coarse
// ones at least one recovery is wrong in every lane. Returns 1 when the recovery can be trusted.
float lilSSRT_QuadFineDerivativesAvailable(uint2 parity, float sx, float sy)
{
    float probe = (parity.x & parity.y) != 0u ? 1.0 : 0.0;
#if defined(LILSSRT_AO_RTAO)
    float dx = ddx_fine(probe);
    float dy = ddy_fine(probe);
    float otherRow = probe + sy * dy;
    // For x*y on a binary quad the slopes are y, x, and 1-y on the opposite row.
    return all(float3(dx, dy, ddx_fine(otherRow)) == float3(parity.y, parity.x, 1u - parity.y)) ? 1.0 : 0.0;
#else
    float probeX = probe + sx * ddx_fine(probe);
    float probeY = probe + sy * ddy_fine(probe);
    float probeXY = probeY + sx * ddx_fine(probeY);
    float expectedX = ((parity.x ^ 1u) & parity.y) != 0u ? 1.0 : 0.0;
    float expectedY = (parity.x & (parity.y ^ 1u)) != 0u ? 1.0 : 0.0;
    float expectedXY = ((parity.x ^ 1u) & (parity.y ^ 1u)) != 0u ? 1.0 : 0.0;
    float error = abs(probeX - expectedX) + abs(probeY - expectedY) + abs(probeXY - expectedXY);
    return error < 0.01 ? 1.0 : 0.0;
#endif
}

#endif // LILSSRT_AO_ANY

//----------------------------------------------------------------------------------------------------------------------
// Fake bounce light

#if defined(LILSSRT_FAKE_BOUNCE)
float3 lilSSRT_FakeBounceNormal(float3 normalWS)
{
    return normalize(mul((float3x3)unity_WorldToObject, normalWS));
}

float lilSSRT_FakeBounceDirectionWeight(float3 normalFB, float3 direction, float power)
{
    float directional = dot(normalFB, direction);
    float blendStart = lerp(0.0, -1.0, saturate(_FakeBounceNormalBlend));
    float softDirectional = smoothstep(blendStart, 1.0, directional);
    return pow(softDirectional, power);
}

float3 lilSSRT_SampleFakeBounce(float3 normalFB)
{
    if(!lilSSRT_IsEnabled(_FakeBounceLight) || _FakeBounceStrength <= LILSSRT_EPSILON) return 0.0;

    float power = max(_FakeBouncePower, LILSSRT_EPSILON);
    float blur = max(_FakeBounceBlur, 0.0);
    float diagonal = 0.70710678;

    float3 dirDown = float3(0.0, -1.0, 0.0);
    float3 dirRight = float3(diagonal, diagonal, 0.0);
    float3 dirLeft = float3(-diagonal, diagonal, 0.0);
    float3 dirFront = float3(0.0, diagonal, diagonal);
    float3 dirBack = float3(0.0, diagonal, -diagonal);

    float weightDown = lilSSRT_FakeBounceDirectionWeight(normalFB, dirDown, power);
    float weightRight = lilSSRT_FakeBounceDirectionWeight(normalFB, dirRight, power);
    float weightLeft = lilSSRT_FakeBounceDirectionWeight(normalFB, dirLeft, power);
    float weightFront = lilSSRT_FakeBounceDirectionWeight(normalFB, dirFront, power);
    float weightBack = lilSSRT_FakeBounceDirectionWeight(normalFB, dirBack, power);
    float weightSum = weightDown + weightRight + weightLeft + weightFront + weightBack;
    if(weightSum <= LILSSRT_EPSILON) return 0.0;

    float2 uvDown = saturate(float2(normalFB.x, normalFB.z) * 0.5 + 0.5);
    float2 uvRight = saturate(float2(-normalFB.z, dot(normalFB, float3(-diagonal, diagonal, 0.0))) * 0.5 + 0.5);
    float2 uvLeft = saturate(float2(normalFB.z, dot(normalFB, float3(diagonal, diagonal, 0.0))) * 0.5 + 0.5);
    float2 uvFront = saturate(float2(normalFB.x, dot(normalFB, float3(0.0, diagonal, -diagonal))) * 0.5 + 0.5);
    float2 uvBack = saturate(float2(-normalFB.x, dot(normalFB, float3(0.0, diagonal, diagonal))) * 0.5 + 0.5);

    float3 light = 0.0;
    light += _FakeBounceTexDown.SampleLevel(lil_sampler_linear_repeat, uvDown, blur).rgb * weightDown;
    light += _FakeBounceTexRight.SampleLevel(lil_sampler_linear_repeat, uvRight, blur).rgb * weightRight;
    light += _FakeBounceTexLeft.SampleLevel(lil_sampler_linear_repeat, uvLeft, blur).rgb * weightLeft;
    light += _FakeBounceTexFront.SampleLevel(lil_sampler_linear_repeat, uvFront, blur).rgb * weightFront;
    light += _FakeBounceTexBack.SampleLevel(lil_sampler_linear_repeat, uvBack, blur).rgb * weightBack;
    return max(0.0, light / weightSum) * _FakeBounceColor.rgb * _FakeBounceColor.a * _FakeBounceStrength;
}

void ApplySSRTLighting(inout lilFragData fd)
{
    float3 bounceLight = lilSSRT_SampleFakeBounce(lilSSRT_FakeBounceNormal(normalize(fd.N)));
    if(dot(bounceLight, bounceLight) <= LILSSRT_EPSILON) return;

    float mask = LIL_SAMPLE_2D(_FakeBounceMask, lil_sampler_linear_repeat, fd.uvMain).r;
    float maskFactor = lilSSRT_IsEnabled(_FakeBounceInvertMask) ? 1.0 - mask : mask;
    maskFactor = lerp(1.0, maskFactor, saturate(_FakeBounceMaskStrength));
    if(maskFactor <= LILSSRT_EPSILON) return;

    float3 baseColor = fd.col.rgb;
    float3 headroom = saturate(1.0 - baseColor);
    bool preventBlowout = lilSSRT_IsEnabled(_FakeBouncePreventBlowout);
    int blendMode = lilSSRT_EnumValue(_FakeBounceBlendMode, LILSSRT_BLEND_COLOR_BOOST, LILSSRT_BLEND_ADD);
    float3 result = baseColor + (preventBlowout ? min(bounceLight, headroom) : bounceLight);

    if(blendMode == LILSSRT_BLEND_SCREEN)
    {
        result = 1.0 - (1.0 - baseColor) * (1.0 - saturate(bounceLight));
    }
    else if(blendMode == LILSSRT_BLEND_MULTIPLY)
    {
        result = baseColor * max(bounceLight, 0.0);
    }
    else if(blendMode == LILSSRT_BLEND_REPLACE)
    {
        result = bounceLight;
    }
    else if(blendMode == LILSSRT_BLEND_COLOR_BOOST)
    {
        float3 boost = baseColor * max(bounceLight, 0.0) * 2.0;
        result = baseColor + (preventBlowout ? min(boost, headroom) : boost);
    }

    fd.col.rgb = lerp(baseColor, result, saturate(maskFactor));
}
#else
void ApplySSRTLighting(inout lilFragData fd)
{
}
#endif

//----------------------------------------------------------------------------------------------------------------------
// AO composite

#if defined(LILSSRT_ADAPTIVE_ACTIVE)
float2 lilSSRT_AdaptiveProbe(float2 uv, uint quadIndex, float3 positionVS, float3 geometricNormalVS, float radius)
{
    float2 eyeSize = lilSSRT_GetEyeScreenSize();
    float radiusPx = radius * lilSSRT_PixelsPerUnit(eyeSize, -positionVS.z);
    float normalLengthSquared = dot(geometricNormalVS, geometricNormalVS);
    [branch] if(radiusPx <= 1.0 || normalLengthSquared <= 1e-36) return 0.0;

    float3 normalVS = geometricNormalVS * rsqrt(normalLengthSquared);
    if(dot(normalVS, -positionVS) < 0.0) normalVS = -normalVS;
    // Opposite probes per lane. A quad covers both diagonals and two radii.
    float2 axis = (quadIndex & 1u) != 0u ? float2(0.8660254, 0.5) : float2(-0.5, 0.8660254);
    bool outerProbe = (quadIndex & 2u) != 0u;
    radius = outerProbe ? radius : min(radius, LILSSRT_CONTACT_SEARCH_RADIUS);
    radiusPx = radius * lilSSRT_PixelsPerUnit(eyeSize, -positionVS.z);
    float fraction = outerProbe ? 0.67 : 0.33;
    float2 offset = axis * max(1.3, radiusPx * fraction) / eyeSize;
    float invRadius = rcp(radius);
    float minHeight = _LilSSRTAOMinOccluderHeight;
    float invMinHeight = rcp(max(minHeight, LILSSRT_EPSILON));
    float bias = max(radius / radiusPx * 0.5, 0.0001);
    float2 hits = 0.0;
    [unroll]
    for(int i = 0; i < 2; i++)
    {
        float2 sampleUV = uv + (i == 0 ? offset : -offset);
        float inBounds = (all(sampleUV >= 0.0) && all(sampleUV <= 1.0)) ? 1.0 : 0.0;
        sampleUV = saturate(sampleUV);
        float depth = lilSSRT_SampleLinearDepthUV(sampleUV);
        float3 delta = lilSSRT_ViewPosFromEyeUV(sampleUV, depth) - positionVS;
        float height = dot(delta, normalVS);
        float rise = (height - bias) * invRadius;
        float distanceWeight = saturate(4.0 * (1.0 - dot(delta, delta) * invRadius * invRadius));
        float hit = smoothstep(0.0, 0.06, rise) * distanceWeight * inBounds;
        hit *= lilSSRT_OccluderHeightWeight(height, minHeight, invMinHeight);
        hits[i] = hit;
    }
    return float2(max(hits.x, hits.y), min(hits.x, hits.y));
}

#define LILSSRT_ADAPTIVE_PIXEL_HIGH lilSSRT_DynAdaptiveHigh()
#endif

#if defined(LILSSRT_AO_ANY)
// The grab target can be UNorm. Keep the full calibrated vertex signal in range.
float lilSSRT_BandSignalRange()
{
    return max(1.0, lilSSRT_AOAlgorithmStrengthScale(lilSSRT_DefaultVertex)
        * lilSSRT_PixelBudgetStrengthScale(lilSSRT_DefaultPixelHigh));
}

void lilSSRT_CompositeBands(inout lilFragData fd, float3 bands, int debugMode)
{
#if defined(LILSSRT_AO_RTAO)
    [branch] if(all(bands == 0.0))
    {
        if(debugMode == LILSSRT_DEBUG_AO_ONLY) fd.col.rgb = 1.0;
        return;
    }
#endif
    float3 strengths = float3(_LilSSRTAONearStrength, _LilSSRTAOSecondaryStrength, _LilSSRTAOTertiaryStrength);
    float3 signal = bands * clamp(strengths, 0.0, 2.0);
    float3 opacity = float3(lilSSRT_ApplyAOContrast(signal.x), lilSSRT_ApplyAOContrast(signal.y),
        lilSSRT_ApplyAOContrast(signal.z));
    float3 contribution = saturate(opacity * lilSSRT_OverallStrength());
    float summedOpacity = contribution.x + contribution.y + contribution.z;
    // A single convex color blend. Sub-saturated bands keep their own signal
    // when another band finds a blocker in a different direction.
    contribution /= max(1.0, summedOpacity);
    float totalOpacity = saturate(summedOpacity);
    if(debugMode == LILSSRT_DEBUG_AO_ONLY)
    {
        fd.col.rgb = (1.0 - totalOpacity).xxx;
        return;
    }
    if(_LilSSRTAOUseBandColors < 0.5)
    {
        fd.col.rgb *= lerp(1.0.xxx, _LilSSRTAOSingleColor.rgb, totalOpacity * saturate(_LilSSRTAOSingleColor.a));
        return;
    }

    // Blend the three independently tinted results once, including each tint's alpha.
    float3 tint = 1.0.xxx
        + contribution.x * saturate(_LilSSRTAOColor.a) * (_LilSSRTAOColor.rgb - 1.0)
        + contribution.y * saturate(_LilSSRTAOSecondaryColor.a) * (_LilSSRTAOSecondaryColor.rgb - 1.0)
        + contribution.z * saturate(_LilSSRTAOTertiaryColor.a) * (_LilSSRTAOTertiaryColor.rgb - 1.0);
    fd.col.rgb *= tint;
}
#endif

void lilSSRT_ApplyAO(inout lilFragData fd, float4 ssrtData)
{
#if !defined(LILSSRT_AO_ANY)
    return;
#elif defined(LIL_OUTLINE)
    // The outline pass draws an inverted shell around the silhouette: seen from its flipped normal the real
    // surface is one solid occluder, so the shell would render as a black band. It keeps its own colour, and
    // the debug views draw it white so it does not read as occlusion.
    if(lilSSRT_EnumValue(_LilSSRTAODebugMode, LILSSRT_DEBUG_ADAPTIVE_PIXEL_WEIGHT, LILSSRT_DEBUG_OFF) != LILSSRT_DEBUG_OFF) fd.col.rgb = 1.0;
    return;
#else
    //------------------------------------------------------------------------------------------------------------------
    // Phase A: everything a 2x2 quad exchanges is computed in uniform control flow, before any return.
#if defined(LILSSRT_FACE_CAPTURE)
    const int debugMode = LILSSRT_DEBUG_OFF;
#else
    int debugMode = lilSSRT_EnumValue(_LilSSRTAODebugMode, LILSSRT_DEBUG_ADAPTIVE_PIXEL_WEIGHT, LILSSRT_DEBUG_OFF);
#endif
#if defined(LIL_PASS_FORWARDADD)
    // AO only scales the colour. Where this light adds nothing to a whole 2x2 quad (out of range or
    // shadowed) the result is zero either way; the quad leaves together, so sharing stays intact.
    {
        float2 addSign = 1.0 - 2.0 * float2((uint2)fd.positionCS.xy & 1u);
        float lit = debugMode != LILSSRT_DEBUG_OFF || any(fd.col.rgb != 0.0) ? 1.0 : 0.0;
        float litRow = max(lit, lit + addSign.x * ddx_fine(lit));
        [branch] if(max(litRow, litRow + addSign.y * ddy_fine(litRow)) == 0.0) return;
    }
#endif
    bool hasDepthTexture = lilSSRT_HasDepthTexture();
    float viewDistance = ssrtData.w;
    bool usesDistanceFade = lilSSRT_UsesDistanceFade();
    // Implicit-gradient texture sample: keep it out of any branch.
    float maskFactor = lilSSRT_ReadMaskFactor(fd.uvMain);

    // Transparent surfaces skip AO when an opaque surface is in front of them. Opaque and cutout surfaces
    // must not run this test: outline depth from the same mesh would register as a nearer occluder.
    bool occludedByFront = false;
#if LIL_RENDER == 2
    if(hasDepthTexture)
    {
        float2 frontUV = lilSSRT_GetScreenUV(fd);
        float surfaceDepth = lilSSRT_LinearizeDepth(fd.positionCS.z, frontUV);
        float frontDepth = lilSSRT_SampleLinearDepthUV(frontUV);
        float depthTolerance = max(surfaceDepth * 0.0001, LILSSRT_EPSILON);
        occludedByFront = frontDepth + depthTolerance < surfaceDepth;
    }
#endif

    bool evaluate = hasDepthTexture
        && lilSSRT_OverallStrength() > LILSSRT_EPSILON
        && !(usesDistanceFade && viewDistance >= _LilSSRTAODistanceFadeMax)
        && maskFactor > LILSSRT_EPSILON
        && !occludedByFront
        && (debugMode == LILSSRT_DEBUG_OFF
            || debugMode == LILSSRT_DEBUG_AO_ONLY
            || debugMode == LILSSRT_DEBUG_QUAD_WEIGHT
            || debugMode == LILSSRT_DEBUG_BENT_NORMAL
            || debugMode == LILSSRT_DEBUG_ADAPTIVE_PIXEL_WEIGHT);

    float3 scaleAO = 1.0.xxx;
    float3 bentNormalVS = 0.0.xxx;
    float quadWeight = 0.0;
    float pixelMix = 0.0;
    float3 pixelVisibility = 1.0.xxx;

#if !defined(LILSSRT_VERTEX_ACTIVE) || defined(LILSSRT_ADAPTIVE_ACTIVE)
    // Geometric (triangle) normal from the screen-space derivatives of the fragment position. SV_Position
    // depth is affine across a triangle, so the reconstructed positions of the whole quad lie exactly on the
    // triangle plane and the cross product is the exact face normal (helper lanes included). Computed in
    // uniform control flow before any branch or return.
    float2 fragUV = lilSSRT_GetScreenUV(fd);
    float2 phase = 0.5 + lilSSRT_PixelJitter(fd.uv0, fd.positionCS.xy);
    float3 fragPositionVS = lilSSRT_ViewPosFromEyeUV(fragUV, lilSSRT_LinearizeDepth(fd.positionCS.z, fragUV));
    float3 geometricNormalVS = cross(ddx(fragPositionVS), ddy(fragPositionVS));
#endif

#if defined(LILSSRT_VERTEX_ACTIVE)
    if(lilSSRT_DefaultVertex) scaleAO = saturate(ssrtData.xyz);
#endif

#if defined(LILSSRT_QUAD_SHARE_ACTIVE)
    uint2 parity = (uint2)fd.positionCS.xy & 1u;
    float sx = parity.x != 0u ? -1.0 : 1.0;
    float sy = parity.y != 0u ? -1.0 : 1.0;
    float fineDerivatives = lilSSRT_QuadFineDerivativesAvailable(parity, sx, sy);
    uint quadIndex = lilSSRT_QuadIndex(fd.positionCS.xy);
    bool samplePixel = evaluate;
    #if defined(LILSSRT_DYNAMIC_ALL_PATHS)
    bool dynamicAdaptive = lilSSRT_DynMode() == LILSSRT_MODE_ADAPTIVE;
    // Without sharing (Vertex, ScreenShot) every neighbour weight becomes zero.
    if(!lilSSRT_DynShared() && !dynamicAdaptive) { quadIndex = 0u; fineDerivatives = 0.0; }
    samplePixel = evaluate && lilSSRT_DynMode() == LILSSRT_MODE_PIXEL;
    #endif
    #if defined(LILSSRT_ADAPTIVE_ACTIVE)
    float3 radii = lilSSRT_EffectiveRadii();
    float searchRadius = max(radii.x, max(radii.y, radii.z));
    float3 vertexSignal = lilSSRT_CalibratedSignal(scaleAO, true, false);
    // Use the unclamped interpolant for the gradient: saturated triangles can
    // look flat even when their vertex samples disagree substantially.
    float rawNearSignal = (1.0 - ssrtData.x) * lilSSRT_AOAlgorithmStrengthScale(true);
    float core = lilSSRT_ApplyAOContrast(vertexSignal.x * maskFactor * saturate(fd.col.a)) * lilSSRT_OverallStrength();
    float gradient = abs(ddx_fine(rawNearSignal)) + abs(ddy_fine(rawNearSignal));
    float coreWeight = smoothstep(0.65, 0.88, core) * (1.0 - smoothstep(0.012, 0.045, gradient));
    float edge = smoothstep(0.004, 0.035, max(vertexSignal.x, max(vertexSignal.y, vertexSignal.z)));
    bool usePixel = evaluate && (debugMode == LILSSRT_DEBUG_OFF
        || debugMode == LILSSRT_DEBUG_AO_ONLY || debugMode == LILSSRT_DEBUG_ADAPTIVE_PIXEL_WEIGHT);
    usePixel = usePixel && dynamicAdaptive;
    float2 evidence = 0.0;
    [branch] if(usePixel && (edge < 1.0 || coreWeight > 0.0))
        evidence = lilSSRT_AdaptiveProbe(fragUV, quadIndex, fragPositionVS, geometricNormalVS, searchRadius);

    // Require nearby occlusion on both sides to trust a saturated vertex core.
    // One-sided occlusion can be a thin edge spread across a large triangle.
    coreWeight *= smoothstep(0.45, 0.90, evidence.y);
    float risk = evidence.x;

    // Share the probe evidence across a quad so thin occluders found by only
    // one lane can recruit its neighbours. Keep derivatives outside branches.
    float riskAcross = risk + sx * ddx_fine(risk);
    float riskRow = max(risk, riskAcross);
    float riskOtherRow = riskRow + sy * ddy_fine(riskRow);
    risk = lerp(risk, max(riskRow, riskOtherRow), fineDerivatives);
    pixelMix = usePixel ? (1.0 - coreWeight) * max(edge, risk) : 0.0;

    // If any lane needs Pixel High, run all eligible lanes so the 2x2
    // evaluator still gets its full set of directions on that surface.
    float mixRow = max(pixelMix, pixelMix + sx * ddx_fine(pixelMix));
    float maxMix = max(pixelMix, lerp(pixelMix, max(mixRow, mixRow + sy * ddy_fine(mixRow)), fineDerivatives));
    if(dynamicAdaptive)
    samplePixel = evaluate && maxMix > LILSSRT_EPSILON;
    #endif
    LilSSRTAOOutput result;
    result.visibility = 1.0.xxx;
    result.bentNormalVS = 0.0.xxx;
    result.normalVS = 0.0.xxx;
    result.centerDepth = 0.0;
    result.weight = 0.0;
    float4 payload = 0.0.xxxx;   // (visibility * weight, weight)
    float4 geo = 0.0.xxxx;       // (view-space normal, centre depth)
    // The evaluator only uses SampleLevel, so it may sit inside a per-lane branch. Lanes that skip it
    // exchange a zero weight and never contribute.
    [branch]
    if(samplePixel)
    {
        result = lilSSRT_EvaluateAOEx(fd, phase, quadIndex, geometricNormalVS, debugMode == LILSSRT_DEBUG_BENT_NORMAL, fineDerivatives > 0.5);
#if LIL_RENDER == 2
        // The depth texture never contains a transparent surface, so the depth agreement is meaningless
        // here; share on the geometric test alone.
        float shareWeight = 1.0;
#else
        float shareWeight = result.weight;
#endif
        payload = float4(result.visibility * shareWeight, shareWeight);
        geo = float4(result.normalVS, result.centerDepth);
    }

#if defined(LILSSRT_DYNAMIC_ALL_PATHS) && defined(LILSSRT_AO_RTAO)
    bool earlyOut = true;
    earlyOut = lilSSRT_DynPixelHigh() && lilSSRT_DynRTAO();
    // A weighted average cannot create occlusion if every contributing lane is
    // already within the calibration dead zone.
    if(earlyOut && (debugMode == LILSSRT_DEBUG_OFF || debugMode == LILSSRT_DEBUG_AO_ONLY))
    {
        float minVisibility = min(result.visibility.x, min(result.visibility.y, result.visibility.z));
        bool hasSignal = 1.0 - minVisibility > lilSSRT_AOOcclusionDeadZone(false);

        float signal = hasSignal ? 1.0 : 0.0;
        float row = max(signal, signal + sx * ddx_fine(signal));
        [branch] if(fineDerivatives > 0.5 && max(row, row + sy * ddy_fine(row)) == 0.0)
        {
#if defined(LILSSRT_FACE_CAPTURE)
            fd.col.rgb = 0.0;
#else
            if(debugMode == LILSSRT_DEBUG_AO_ONLY) fd.col.rgb = 1.0;
#endif
            return;
        }
    }
#endif
    // Exact 2x2 neighbour recovery with fine derivatives. sx / sy point from this lane to its neighbour.
    float4 payloadX = lilSSRT_QuadNeighbourX(payload, sx);
    float4 payloadY = lilSSRT_QuadNeighbourY(payload, sy);
    float4 payloadXY = lilSSRT_QuadNeighbourX(payloadY, sx);
    float4 geoX = lilSSRT_QuadNeighbourX(geo, sx);
    float4 geoY = lilSSRT_QuadNeighbourY(geo, sy);
    float4 geoXY = lilSSRT_QuadNeighbourX(geoY, sx);

    float3 sharedVisibility = result.visibility;
    #if defined(LILSSRT_ADAPTIVE_ACTIVE)
    [branch] if(samplePixel || lilSSRT_DynMode() != LILSSRT_MODE_ADAPTIVE)
    {
    #endif
    float neighbourRadius = lilSSRT_EffectiveRadii().x;
    float invPlaneTolerance = rcp(geo.w * 0.005 + 0.25 * neighbourRadius);
    float3 viewRay = lilSSRT_ViewPosFromEyeUV(fragUV, 1.0);
    float2 rayStep = 2.0 * float2(sx, sy) /
        (lilSSRT_GetEyeScreenSize() * float2(UNITY_MATRIX_P._m00, UNITY_MATRIX_P._m11));
#if UNITY_UV_STARTS_AT_TOP
    rayStep.y = -rayStep.y;
#endif
    // Position = view ray * depth. Project the common ray and each pixel step onto
    // the tangent-plane normal once, then combine them with the recovered depths.
    float rayOnNormal = dot(viewRay, geo.xyz);
    float2 stepOnNormal = rayStep * geo.xy;
    float planeX = (geoX.w - geo.w) * rayOnNormal + geoX.w * stepOnNormal.x;
    float planeY = (geoY.w - geo.w) * rayOnNormal + geoY.w * stepOnNormal.y;
    float planeXY = (geoXY.w - geo.w) * rayOnNormal + geoXY.w * (stepOnNormal.x + stepOnNormal.y);
    float wX = lilSSRT_QuadNeighbourWeight(geoX.xyz, geo.xyz, planeX, invPlaneTolerance) * fineDerivatives;
    float wY = lilSSRT_QuadNeighbourWeight(geoY.xyz, geo.xyz, planeY, invPlaneTolerance) * fineDerivatives;
    float wXY = lilSSRT_QuadNeighbourWeight(geoXY.xyz, geo.xyz, planeXY, invPlaneTolerance) * fineDerivatives;
    float3 numerator = payload.xyz + payloadX.xyz * wX + payloadY.xyz * wY + payloadXY.xyz * wXY;
    float denominator = payload.w + payloadX.w * wX + payloadY.w * wY + payloadXY.w * wXY;
    sharedVisibility = denominator > LILSSRT_EPSILON ? numerator / denominator : result.visibility;
    quadWeight = denominator * 0.25;
    #if defined(LILSSRT_ADAPTIVE_ACTIVE)
    }
    pixelVisibility = sharedVisibility;
    if(lilSSRT_DynMode() == LILSSRT_MODE_PIXEL) scaleAO = sharedVisibility;
    #else
    scaleAO = sharedVisibility;
    #endif
    bentNormalVS = result.bentNormalVS;
#elif !defined(LILSSRT_VERTEX_ACTIVE)
    [branch]
    if(evaluate)
    {
        LilSSRTAOOutput result = lilSSRT_EvaluateAOEx(fd, phase, 0u, geometricNormalVS,
            debugMode == LILSSRT_DEBUG_BENT_NORMAL, false);
        scaleAO = result.visibility;
        bentNormalVS = result.bentNormalVS;
        quadWeight = 1.0;
    }
#endif

    //------------------------------------------------------------------------------------------------------------------
    // Phase B: debug views and early outs.
    if(debugMode == LILSSRT_DEBUG_VERTEX_EYE
        || debugMode == LILSSRT_DEBUG_VERTEX_SCREEN_UV
        || debugMode == LILSSRT_DEBUG_VERTEX_AO_RAW)
    {
#if defined(LILSSRT_VERTEX_ACTIVE)
        fd.col.rgb = lilSSRT_DefaultVertex ? saturate(ssrtData.xyz) : float3(1.0, 0.0, 1.0);
#else
        // Magenta means this material variant is evaluating AO per pixel, so
        // no Vertex AO payload exists to inspect.
        fd.col.rgb = float3(1.0, 0.0, 1.0);
#endif
        return;
    }

    if(debugMode == LILSSRT_DEBUG_DEPTH)
    {
        fd.col.rgb = hasDepthTexture ? lilSSRT_DebugDepth(lilSSRT_GetScreenUV(fd)).xxx : 1.0.xxx;
        return;
    }

    if(debugMode == LILSSRT_DEBUG_SCREEN_UV)
    {
        float2 debugUV = lilSSRT_GetScreenUV(fd);
        fd.col.rgb = float3(debugUV, 0.0);
        return;
    }

    if(debugMode == LILSSRT_DEBUG_QUAD_WEIGHT)
    {
#if defined(LILSSRT_DYNAMIC_ALL_PATHS)
        fd.col.rgb = lilSSRT_DynShared() || lilSSRT_DynMode() == LILSSRT_MODE_ADAPTIVE
            ? saturate(quadWeight).xxx : float3(1.0, 0.0, 1.0);
#elif defined(LILSSRT_QUAD_SHARE_ACTIVE)
        fd.col.rgb = saturate(quadWeight).xxx;
#else
        // Magenta: this variant does not share quads (vertex evaluation or a non-sharing pass).
        fd.col.rgb = float3(1.0, 0.0, 1.0);
#endif
        return;
    }

    if(debugMode == LILSSRT_DEBUG_ADAPTIVE_PIXEL_WEIGHT)
    {
#if defined(LILSSRT_ADAPTIVE_ACTIVE)
        fd.col.rgb = lilSSRT_DynMode() == LILSSRT_MODE_ADAPTIVE ? pixelMix.xxx : float3(1.0, 0.0, 1.0);
#else
        fd.col.rgb = float3(1.0, 0.0, 1.0);
#endif
        return;
    }

    if(debugMode == LILSSRT_DEBUG_BENT_NORMAL)
    {
#if defined(LILSSRT_VERTEX_ACTIVE)
        fd.col.rgb = lilSSRT_DefaultVertex ? float3(1.0, 0.0, 1.0) : bentNormalVS * 0.5 + 0.5;
#else
        fd.col.rgb = bentNormalVS * 0.5 + 0.5;
#endif
        return;
    }

    //------------------------------------------------------------------------------------------------------------------
    // Phase C: composite.
    float3 scaleSignal = lilSSRT_CalibratedSignal(scaleAO, lilSSRT_DefaultVertex, lilSSRT_DefaultPixelHigh);
#if defined(LILSSRT_ADAPTIVE_ACTIVE)
    scaleSignal = lerp(scaleSignal, lilSSRT_CalibratedSignal(pixelVisibility, false, LILSSRT_ADAPTIVE_PIXEL_HIGH), pixelMix);
#endif
#if !defined(LILSSRT_FACE_CAPTURE)
    // Filter the surface AO before applying the material mask and alpha. Each
    // quad belongs to one rasterized primitive, including its helper lanes.
    [branch] if(_LilSSRTAODenoise > 0.0)
    {
        uint2 lane = (uint2)fd.positionCS.xy & 1u;
        float2 direction = 1.0 - 2.0 * float2(lane);
        float weight = evaluate ? maskFactor * saturate(fd.col.a) : 0.0;
        float4 sampleAO = float4(scaleSignal * weight, weight);
        float4 row = 2.0 * sampleAO + direction.x * ddx_fine(sampleAO);
        float4 block = 2.0 * row + direction.y * ddy_fine(row);
        float blend = saturate(_LilSSRTAODenoise) * lilSSRT_QuadFineDerivativesAvailable(lane, direction.x, direction.y);
        scaleSignal = lerp(scaleSignal, block.xyz / max(block.w, LILSSRT_EPSILON), blend);
    }
#endif
    if(!evaluate)
    {
        if(debugMode == LILSSRT_DEBUG_AO_ONLY) fd.col.rgb = 1.0.xxx;
        return;
    }
    float commonOcclusionFactor = maskFactor;
    // Transparent surfaces occlude in proportion to their alpha.
    commonOcclusionFactor *= saturate(fd.col.a);

    if(usesDistanceFade)
    {
        float fadeFactor = smoothstep(_LilSSRTAODistanceFadeMin, _LilSSRTAODistanceFadeMax, viewDistance);
        commonOcclusionFactor *= 1.0 - fadeFactor;
    }

    float3 bands = scaleSignal * commonOcclusionFactor;
#if defined(LILSSRT_FACE_CAPTURE)
    fd.col.rgb = bands / lilSSRT_BandSignalRange();
#else
    lilSSRT_CompositeBands(fd, bands, debugMode);
#endif
#endif
}

#endif
