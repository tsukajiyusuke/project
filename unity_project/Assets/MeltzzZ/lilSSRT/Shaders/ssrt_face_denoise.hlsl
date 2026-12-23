// Only the raw, per-draw AO capture carries this alpha tag.
bool lilSSRT_IsBandSample(float4 value)
{
    return abs(value.a - 0.375) < 0.008;
}

float lilSSRT_DenoiseQuadMax(float value, float2 neighbourSign)
{
    float row = max(value, value + neighbourSign.x * ddx_fine(value));
    return max(row, row + neighbourSign.y * ddy_fine(row));
}

#if defined(LILSSRT_DENOISE_QUAD_SHARE)
float3 lilSSRT_ResolveSharedBands(float3 center, float3 total, float3 weights, float2 neighbourSign)
{
    float3 rowTotal = 2.0 * total + neighbourSign.x * ddx_fine(total);
    float3 rowWeight = 2.0 * weights + neighbourSign.x * ddx_fine(weights);
    return (center + 2.0 * rowTotal + neighbourSign.y * ddy_fine(rowTotal))
        / (1.0 + 2.0 * rowWeight + neighbourSign.y * ddy_fine(rowWeight));
}
#endif

#if defined(LILSSRT_DENOISE_QUAD_SHARE) && defined(LILSSRT_QUAD_SHARE_ACTIVE) && defined(LILSSRT_AO_RTAO)
// Eight or twelve shared pairs give each lane two or three opposite pairs.
// Fetch their colours together, then apply the original depth and spatial weights.
float3 lilSSRT_FilterInteriorPairs(int2 pixel, float3 center, float2 eyeUV, float2 eyeSize,
    float centerDepth, float2 slope, float3 extent, float3 gaussianScale, float3 planeLimit,
    float2 packedTexel, float stepLength, int pairs, int firstPair, float2 axis, float2 rotation, float2 neighbourSign)
{
    float peak = max(center.x, max(center.y, center.z));
    float2 offsets[3];
    float4 positive[3];
    float4 negative[3];
    [unroll]
    for(int i = 0; i < 3; i++)
    {
        int pair = firstPair + 4 * i;
        if(pair >= pairs) break;
        float2 offset = axis * ((pair + 0.5) * stepLength);
        offsets[i] = offset;
        positive[i] = LIL_SAMPLE_SCREEN_LOD(_GrabTexture, lil_sampler_linear_clamp, (pixel + 0.5 + offset) * packedTexel, 0);
        negative[i] = LIL_SAMPLE_SCREEN_LOD(_GrabTexture, lil_sampler_linear_clamp, (pixel + 0.5 - offset) * packedTexel, 0);
        float3 value = max(positive[i].rgb, negative[i].rgb);
        peak = max(peak, max(value.x, max(value.y, value.z)));
        axis = axis * rotation.x + float2(-axis.y, axis.x) * rotation.y;
    }

    // A zero numerator stays zero for any bilateral weights. Include the
    // centre and every tap from all four lanes before skipping depth reads.
    [branch] if(lilSSRT_DenoiseQuadMax(peak, neighbourSign) == 0.0) return 0.0;
    float3 total = 0.0;
    float3 weights = 0.0;
    [unroll]
    for(int j = 0; j < 3; j++)
    {
        int pair = firstPair + 4 * j;
        if(pair >= pairs) break;
        float2 offset = offsets[j];
        float radius = (pair + 0.5) * stepLength;
        float3 spatial = (3.14159265 * stepLength * radius) * exp2(-dot(offset, offset) * gaussianScale);
        spatial *= saturate(extent + 0.5 - max(abs(offset.x), abs(offset.y)));
        float predictedOffset = dot(slope, round(offset));
        [unroll]
        for(int side = 0; side < 2; side++)
        {
            float signOffset = side == 0 ? 1.0 : -1.0;
            float4 tap = side == 0 ? positive[j] : negative[j];
            float depth = lilSSRT_SampleLinearDepthUV(eyeUV + signOffset * offset / eyeSize);
            float deviation = abs(depth - (centerDepth + signOffset * predictedOffset));
            float3 weight = lilSSRT_IsBandSample(tap) ? spatial * (1.0 - smoothstep(0.5 * planeLimit, planeLimit, deviation)) : 0.0;
            total += tap.rgb * weight;
            weights += weight;
        }
    }
    return lilSSRT_ResolveSharedBands(center, total, weights, neighbourSign);
}
#endif

// The offset and weights of radial pair i. Advances axis along the golden spiral (wide filter).
void lilSSRT_BandPair(int i, bool wide, inout float2 axis, float2 rotation, float stepLength, float pairBudget,
    float tolerance, float3 extent, float3 gaussianScale, float3 planeLimit, out float2 offset, out float3 spatial, out float3 limit)
{
    if(wide)
    {
        float radius = (i + 0.5) * stepLength;
        offset = axis * radius;
        axis = axis * rotation.x + float2(-axis.y, axis.x) * rotation.y;
        // Each pair represents an annulus of area proportional to its radius.
        spatial = (3.14159265 * stepLength * radius) * exp2(-dot(offset, offset) * gaussianScale);
        spatial *= min(1.0, pairBudget - i);
        spatial *= saturate(extent + 0.5 - max(abs(offset.x), abs(offset.y)));
        limit = planeLimit;
    }
    else
    {
        offset = float2(i % 5 - 2, i / 5 - 2);
        spatial = 1.0;
        limit = 2.0 * tolerance * (1.0 + 0.10 * dot(offset, offset));
    }
}

// The unshared 5x5 filter (Low and Medium): the same taps and sums as the general loop, in the same order.
// A fixed count lets the compiler issue the reads together instead of one loop trip at a time, and an
// empty footprint (all colours zero) returns zero without any depth read: its numerator is zero.
float3 lilSSRT_IntegrateBox(int2 pixel, float3 center, float2 eyeUV, float2 eyeSize, float centerDepth,
    float2 slope, float tolerance)
{
    bool occupied = any(center != 0.0);
    [branch] if(!occupied)
    {
        [unroll]
        for(int j = 0; j < 12; j++)
        {
            float2 offset = float2(j % 5 - 2, j / 5 - 2);
            [unroll]
            for(int side = 0; side < 2; side++)
            {
                float2 delta = (side == 0 ? 1.0 : -1.0) * offset;
                float2 uv = eyeUV + delta / eyeSize;
                if(any(uv < 0.5 / eyeSize) || any(uv > 1.0 - 0.5 / eyeSize)) continue;
                float4 tap = LIL_SAMPLE_SCREEN_CS(_GrabTexture, pixel + (int2)delta);
                occupied = occupied || (lilSSRT_IsBandSample(tap) && any(tap.rgb != 0.0));
            }
        }
        if(!occupied) return 0.0;
    }
    float3 total = center;
    float3 weights = 1.0;
    [unroll]
    for(int i = 0; i < 12; i++)
    {
        float2 offset = float2(i % 5 - 2, i / 5 - 2);
        float3 limit = 2.0 * tolerance * (1.0 + 0.10 * dot(offset, offset));
        float predictedOffset = dot(slope, round(offset));
        [unroll]
        for(int side = 0; side < 2; side++)
        {
            float signOffset = side == 0 ? 1.0 : -1.0;
            float2 delta = signOffset * offset;
            float2 uv = eyeUV + delta / eyeSize;
            if(any(uv < 0.5 / eyeSize) || any(uv > 1.0 - 0.5 / eyeSize)) continue;
            float4 tap = LIL_SAMPLE_SCREEN_CS(_GrabTexture, pixel + (int2)delta);
            if(!lilSSRT_IsBandSample(tap)) continue;
            float depth = lilSSRT_SampleLinearDepthUV(uv);
            float deviation = abs(depth - (centerDepth + signOffset * predictedOffset));
            float3 w = 1.0 * (1.0 - smoothstep(0.5 * limit, limit, deviation));
            total += tap.rgb * w;
            weights += w;
        }
    }
    return total / weights;
}

float3 lilSSRT_IntegrateBands(int2 pixel, float4 center, float2 eyeUV, float2 eyeSize, float centerDepth,
    float2 slope, float tolerance, float3 extent, float3 gaussianScale, float3 planeLimit,
    bool wide, float maxExtent, float pairBudget, bool share, float2 orientation)
{
    [branch] if(!wide && !share)
        return lilSSRT_IntegrateBox(pixel, center.rgb, eyeUV, eyeSize, centerDepth, slope, tolerance);
    int pairs = (int)ceil(pairBudget);
    float stepLength = maxExtent * 1.2 / pairBudget;
    float2 packedTexel = rcp(lilSSRT_GetPackedScreenSize());
    float3 total = center.rgb;
    float3 weights = 1.0;
    // Opposite taps cancel directional bias. Rotate each pair by the golden angle.
    float2 axis = orientation;
    int firstPair = 0;
    int pairStride = 1;
    float2 rotation = float2(-0.73736888, 0.67549029);
#if defined(LILSSRT_DENOISE_QUAD_SHARE)
    // When all three blur bands span many pixels, adjacent lanes can integrate
    // different radial pairs over almost the same footprint.
    uint2 parity = (uint2)pixel & 1u;
    float2 neighbourSign = 1.0 - 2.0 * float2(parity);
    if(share)
    {
        firstPair = (int)(parity.x + 2u * parity.y);
        pairStride = 4;
        // First four directions and the four-pair rotation of the golden spiral.
        float2 localAxis = parity.y == 0u ? (parity.x == 0u ? float2(1,0) : rotation)
            : (parity.x == 0u ? float2(0.08742573, -0.99617104) : float2(0.60843886, 0.79360075));
        axis = localAxis.x * orientation + localAxis.y * float2(-orientation.y, orientation.x);
        rotation = float2(-0.98471349, -0.17418195);
        total = 0.0;
        weights = 0.0;

#if defined(LILSSRT_QUAD_SHARE_ACTIVE) && defined(LILSSRT_AO_RTAO)
        float2 edgeDistance = min(eyeUV, 1.0 - eyeUV) * eyeSize;
        bool interior = wide && LILSSRT_AO_QUALITY == 2.0 && (pairBudget == 8.0 || pairBudget == 12.0)
            && all(edgeDistance > maxExtent * 1.2 + 2.0);
        // This path serves shared Pixel and Adaptive RTAO only.
        interior = interior && lilSSRT_DynRTAO() && (lilSSRT_DynShared() || lilSSRT_DynMode() == LILSSRT_MODE_ADAPTIVE);
        [branch] if(lilSSRT_DenoiseQuadMax(interior ? 0.0 : 1.0, neighbourSign) == 0.0)
            return lilSSRT_FilterInteriorPairs(pixel, center.rgb, eyeUV, eyeSize, centerDepth, slope,
                extent, gaussianScale, planeLimit, packedTexel, stepLength, pairs, firstPair, axis, rotation, neighbourSign);
#endif

        // For an empty footprint the weighted numerator is zero regardless
        // of depth. Inspect the same samples, including all four lanes.
        float needsFilter = any(center.rgb != 0.0) || centerDepth >= 0.055 ? 1.0 : 0.0;
        [branch] if(lilSSRT_DenoiseQuadMax(needsFilter, neighbourSign) == 0.0)
        {
            float2 probeAxis = axis;
            float occupied = 0.0;
            [loop]
            for(int j = firstPair; j < pairs; j += 4)
            {
                float2 offset = probeAxis * ((j + 0.5) * stepLength);
                probeAxis = probeAxis * rotation.x + float2(-probeAxis.y, probeAxis.x) * rotation.y;
                float3 positiveTap = LIL_SAMPLE_SCREEN_LOD(_GrabTexture, lil_sampler_linear_clamp, (pixel + 0.5 + offset) * packedTexel, 0).rgb;
                float3 negativeTap = LIL_SAMPLE_SCREEN_LOD(_GrabTexture, lil_sampler_linear_clamp, (pixel + 0.5 - offset) * packedTexel, 0).rgb;
                occupied = max(occupied, any(positiveTap != 0.0) || any(negativeTap != 0.0) ? 1.0 : 0.0);
            }
            [branch] if(lilSSRT_DenoiseQuadMax(occupied, neighbourSign) == 0.0) return 0.0;
        }
    }
#endif
    // Unshared lanes defer the depth reads of zero-valued taps: such a tap adds only to the denominator, so
    // when the whole numerator is zero the result is zero whatever its weights are.
    // Two words, not an indexed array: a dynamic array write would force the compiler to unroll the loop.
    uint zeroLow = 0u;
    uint zeroHigh = 0u;
    float2 firstAxis = axis;
    [loop]
    for(int i = firstPair; i < (wide ? pairs : 12); i += pairStride)
    {
        float2 offset;
        float3 spatial;
        float3 limit;
        lilSSRT_BandPair(i, wide, axis, rotation, stepLength, pairBudget, tolerance, extent, gaussianScale, planeLimit, offset, spatial, limit);
        // Opposite taps share their spatial weights and plane slope.
        float predictedOffset = dot(slope, round(offset));
        [unroll]
        for(int side = 0; side < 2; side++)
        {
            float signOffset = side == 0 ? 1.0 : -1.0;
            float2 delta = signOffset * offset;
            float2 uv = eyeUV + delta / eyeSize;
            if(any(uv < 0.5 / eyeSize) || any(uv > 1.0 - 0.5 / eyeSize)) continue;
            float4 tap;
            if(wide)
                tap = LIL_SAMPLE_SCREEN_LOD(_GrabTexture, lil_sampler_linear_clamp, (pixel + 0.5 + delta) * packedTexel, 0);
            else
                tap = LIL_SAMPLE_SCREEN_CS(_GrabTexture, pixel + (int2)delta);
            if(!lilSSRT_IsBandSample(tap)) continue;
            if(!share && all(tap.rgb == 0.0))
            {
                uint tapIndex = (uint)i * 2u + (uint)side;
                uint tapBit = 1u << (tapIndex & 31u);
                if(tapIndex < 32u) zeroLow |= tapBit; else zeroHigh |= tapBit;
                continue;
            }
            float depth = lilSSRT_SampleLinearDepthUV(uv);
            float deviation = abs(depth - (centerDepth + signOffset * predictedOffset));
            float3 w = spatial * (1.0 - smoothstep(0.5 * limit, limit, deviation));
            total += tap.rgb * w;
            weights += w;
        }
    }
    [branch] if((zeroLow | zeroHigh) != 0u)
    {
        // total is exact: every deferred tap would have added zero to it.
        if(all(total == 0.0)) return 0.0;
        float2 replayAxis = firstAxis;
        [loop]
        for(int k = firstPair; k < (wide ? pairs : 12); k += pairStride)
        {
            float2 offset;
            float3 spatial;
            float3 limit;
            lilSSRT_BandPair(k, wide, replayAxis, rotation, stepLength, pairBudget, tolerance, extent, gaussianScale, planeLimit, offset, spatial, limit);
            uint pairIndex = (uint)k * 2u;
            uint pairBits = ((pairIndex < 32u ? zeroLow : zeroHigh) >> (pairIndex & 31u)) & 3u;
            if(pairBits == 0u) continue;
            float predictedOffset = dot(slope, round(offset));
            [unroll]
            for(int side = 0; side < 2; side++)
            {
                if(((pairBits >> (uint)side) & 1u) == 0u) continue;
                float signOffset = side == 0 ? 1.0 : -1.0;
                float2 uv = eyeUV + signOffset * offset / eyeSize;
                float depth = lilSSRT_SampleLinearDepthUV(uv);
                float deviation = abs(depth - (centerDepth + signOffset * predictedOffset));
                weights += spatial * (1.0 - smoothstep(0.5 * limit, limit, deviation));
            }
        }
    }
#if defined(LILSSRT_DENOISE_QUAD_SHARE)
    [branch] if(share) return lilSSRT_ResolveSharedBands(center.rgb, total, weights, neighbourSign);
#endif
    return total / weights;
}

float3 lilSSRT_FilterBands(lilFragData fd, int2 pixel, float4 center)
{
    float2 eyeUV = lilSSRT_GetScreenUV(fd);
    float2 eyeSize = lilSSRT_GetEyeScreenSize();
    float centerDepth = lilSSRT_LinearizeDepth(fd.positionCS.z, eyeUV);
    float2 slope = float2(ddx(centerDepth), ddy(centerDepth));
    float pixelsPerUnit = lilSSRT_PixelsPerUnit(eyeSize, centerDepth);
    float tolerance = max(0.0005, 1.5 / pixelsPerUnit);
    float3 radii = lilSSRT_EffectiveRadii();
    float3 extent = clamp(radii * pixelsPerUnit, 5.0, 24.0);
    float3 gaussianScale = 3.5 / (extent * extent);
    float3 planeLimit = max(6.0 * tolerance, min(0.015, 0.5 * radii));
    bool wide = LILSSRT_AO_QUALITY >= 1.5;
    // Vary the spiral orientation before bilateral filtering, retaining opposite tap pairs.
    float2 orientation = float2(1, 0);
    if(wide && _LilSSRTAOSampleJitter > 0.0)
        sincos(lilSSRT_PixelJitter(fd.uv0, fd.positionCS.xy).y, orientation.y, orientation.x);
    float maxExtent = max(extent.x, max(extent.y, extent.z));
    // High keeps the same footprint and redistributes fewer radial pairs over it.
    // Use the material quality here: Adaptive High compiles a Medium AO variant.
    bool high = LILSSRT_AO_QUALITY >= 1.5 && LILSSRT_AO_QUALITY < 2.5;
    float minExtent = min(extent.x, min(extent.y, extent.z));
    float3 localChange = max(abs(ddx_fine(center.rgb)), abs(ddy_fine(center.rgb)));
#if defined(LILSSRT_DENOISE_QUAD_SHARE)
    uint2 parity = (uint2)pixel & 1u;
    float2 neighbourSign = 1.0 - 2.0 * float2(parity);
    bool fineQuad = lilSSRT_QuadFineDerivativesAvailable(parity, neighbourSign.x, neighbourSign.y) > 0.5;
    bool eligible = wide && fineQuad
        && minExtent >= (high ? 6.0 : 12.0)
        && max(abs(slope.x), abs(slope.y)) < tolerance
        && all(eyeUV >= 0.5 / eyeSize) && all(eyeUV <= 1.0 - 0.5 / eyeSize);
    // High shares the smooth receiver plane even behind a foreground occluder.
    // Each individual tap still rejects depth that lies off that plane.
    [branch] if(eligible && !high)
        eligible = abs(lilSSRT_SampleLinearDepthUV(eyeUV) - centerDepth) < tolerance;
    float reject = eligible ? 0.0 : 1.0;
    float rowReject = max(reject, reject + neighbourSign.x * ddx_fine(reject));
    bool share = max(rowReject, rowReject + neighbourSign.y * ddy_fine(rowReject)) < 0.5;
    // ScreenShot pixel evaluation filters every pixel on its own.
    share = share && !(lilSSRT_DynMode() == LILSSRT_MODE_PIXEL && lilSSRT_DynShaderQuality() == 4);
    #if !defined(LILSSRT_VERTEX_ACTIVE) || defined(LILSSRT_DYNAMIC_ALL_PATHS)
    [branch] if(high && share && !lilSSRT_DefaultVertex)
    {
        // Spread opposite pairs across the quad. Narrow bands inside a wide
        // footprint need more radial steps to preserve their contact shadow.
        float budget = max(8.0, ceil(3.0 * maxExtent / minExtent));
        return lilSSRT_IntegrateBands(pixel, center, eyeUV, eyeSize, centerDepth, slope, tolerance, extent, gaussianScale, planeLimit, true, maxExtent, budget, true, orientation);
    }
    #endif
#endif
    // Keep the original radial spacing for vertex-interpolated signals,
    // including Adaptive, and for pixels that cannot share their filter taps.
    int pairs = (int)clamp(ceil(1.34 * maxExtent), 12.0, 32.0);
    if(high)
    {
        // Preserve radial sampling density for a narrow band inside a wider footprint.
        float minimumPairs = 12.0;
        // Probe one corner per lane. Keep the original budget at capture and depth edges.
        float2 signToLane = 1.0 - 2.0 * float2((uint2)pixel & 1u);
        float2 offset = signToLane * (maxExtent * 0.70710678);
        float2 probeUV = (pixel + 0.5 + offset) / lilSSRT_GetPackedScreenSize();
        float4 probe = LIL_SAMPLE_SCREEN_LOD(_GrabTexture, lil_sampler_linear_clamp, probeUV, 0);
        bool boundary = any(localChange > (1.0 / 255.0)) || !lilSSRT_IsBandSample(probe)
            || max(abs(slope.x), abs(slope.y)) > tolerance
            || any(min(eyeUV, 1.0 - eyeUV) * eyeSize < maxExtent + 1.0);
        if(lilSSRT_DenoiseQuadMax(boundary ? 1.0 : 0.0, signToLane) == 0.0)
            minimumPairs = lerp(12.0, 8.0, saturate((minExtent / maxExtent - 0.5) * 4.0));
        float bandBudget = max(minimumPairs, ceil(4.0 * maxExtent / minExtent));
        pairs = (int)min(clamp(ceil(0.84 * maxExtent), 10.0, 20.0), bandBudget);
    }
#if defined(LILSSRT_DENOISE_QUAD_SHARE)
    [branch] if(share)
    {
        // The nearest surfaces fill the view. Preserve the filter radius and
        // fade the last radial pair in as the depth budget increases.
        float budget = pairs;
#if defined(LILSSRT_QUAD_SHARE_ACTIVE)
        if(lilSSRT_DynShared() || lilSSRT_DynMode() == LILSSRT_MODE_ADAPTIVE)
        budget = min(budget, lerp(12.0, 32.0, smoothstep(0.015, 0.055, centerDepth)));
#endif
        return lilSSRT_IntegrateBands(pixel, center, eyeUV, eyeSize, centerDepth, slope, tolerance, extent, gaussianScale, planeLimit, wide, maxExtent, budget, true, orientation);
    }
#endif
    return lilSSRT_IntegrateBands(pixel, center, eyeUV, eyeSize, centerDepth, slope, tolerance, extent, gaussianScale, planeLimit, wide, maxExtent, pairs, false, orientation);
}

// Pixels without a capture of their own, such as resolved multisample edges, take the captures of the
// nearest pixels on the same surface. Far cheaper than evaluating AO again in this pass.
float3 lilSSRT_FillBands(lilFragData fd, int2 pixel)
{
    static const int2 offsets[12] = {
        int2(1, 0), int2(-1, 0), int2(0, 1), int2(0, -1),
        int2(1, 1), int2(-1, 1), int2(1, -1), int2(-1, -1),
        int2(2, 0), int2(-2, 0), int2(0, 2), int2(0, -2) };
    float2 eyeUV = lilSSRT_GetScreenUV(fd);
    float2 eyeSize = lilSSRT_GetEyeScreenSize();
    float centerDepth = lilSSRT_LinearizeDepth(fd.positionCS.z, eyeUV);
    float limit = max(6.0 * max(0.0005, 1.5 / lilSSRT_PixelsPerUnit(eyeSize, centerDepth)), 0.01);
    float3 total = 0.0;
    float weights = 0.0;
    [unroll]
    for(int i = 0; i < 12; i++)
    {
        float4 tap = LIL_SAMPLE_SCREEN_CS(_GrabTexture, pixel + offsets[i]);
        if(!lilSSRT_IsBandSample(tap)) continue;
        float depth = lilSSRT_SampleLinearDepthUV(eyeUV + offsets[i] / eyeSize);
        float weight = 1.0 - smoothstep(0.5 * limit, limit, abs(depth - centerDepth));
        total += tap.rgb * weight;
        weights += weight;
    }
    return weights > 0.0 ? total / weights : 0.0;
}

void lilSSRT_ApplyFaceDenoise(inout lilFragData fd, float4 ssrtData)
{
    int debugMode = lilSSRT_EnumValue(_LilSSRTAODebugMode, LILSSRT_DEBUG_ADAPTIVE_PIXEL_WEIGHT, LILSSRT_DEBUG_OFF);
    if(_LilSSRTAO < 0.5)
    {
        if(debugMode == LILSSRT_DEBUG_AO_ONLY) fd.col.rgb = 1.0;
        return;
    }
    #if defined(LILSSRT_AO_DEBUG)
    // Diagnostic views evaluate the surface here; only their keyword compiles the evaluator into this pass.
    if(debugMode != LILSSRT_DEBUG_OFF && debugMode != LILSSRT_DEBUG_AO_ONLY)
    {
        lilSSRT_ApplyAO(fd, ssrtData);
        return;
    }
    #endif
    int2 pixel = (int2)fd.positionCS.xy;
    float4 center = LIL_SAMPLE_SCREEN_CS(_GrabTexture, pixel);
    float missing = lilSSRT_IsBandSample(center) ? 0.0 : 1.0;
    float2 neighbourSign = 1.0 - 2.0 * float2(pixel & 1);
    // The bilateral filter shares work across the 2x2 quad, so it runs only on fully captured quads.
    float3 bands;
    [branch] if(lilSSRT_DenoiseQuadMax(missing, neighbourSign) > 0.5)
        bands = missing > 0.5 ? lilSSRT_FillBands(fd, pixel) : center.rgb;
    else if(_LilSSRTAODenoise <= 0.0)
        bands = center.rgb;
    else
        bands = lerp(center.rgb, lilSSRT_FilterBands(fd, pixel, center), saturate(_LilSSRTAODenoise));
    lilSSRT_CompositeBands(fd, bands * lilSSRT_BandSignalRange(), debugMode);
}
