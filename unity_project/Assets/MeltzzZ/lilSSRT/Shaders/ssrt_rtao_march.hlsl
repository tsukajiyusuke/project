// RTAO march body. custom_insert.hlsl includes this file once per loop policy: LILSSRT_RTAO_MARCH names the
// function and LILSSRT_RTAO_LOOP is its loop attribute.
LilSSRTAOOutput LILSSRT_RTAO_MARCH(lilFragData fd, float2 phase, uint quadIndex, float3 geometricNormalVS,
    bool computeBentNormal, bool vertex, bool pixelHigh, uint rayCount, int stepCount, uint laneCount, int stepSkip)
{
    // stepSkip: march the outer stepCount steps of a (stepCount + stepSkip)-step schedule.
    LilSSRTAOCenter c = lilSSRT_ResolveCenter(fd, geometricNormalVS, vertex);
    // A pixel phase turns an entire RTAO fan. Jitter within its angular stratum.
    float directionNoise = vertex ? phase.x : 0.5 + (phase.x - 0.5) / (float)laneCount;
    float stepNoise = vertex ? phase.y : 0.5 + (phase.y - 0.5) * 0.5;

    float3 P0 = c.positionVS;
    float3 N = c.normalVS;
    float3 Ng = c.geometricNormalVS;
    float minOccluderHeight = _LilSSRTAOMinOccluderHeight;
    float invMinOccluderHeight = rcp(max(minOccluderHeight, LILSSRT_EPSILON));

    // One march to the largest band radius; bands are classified by the hit distance.
    float3 bandRadius = lilSSRT_EffectiveRadii();
    float3 invBandRadius = rcp(bandRadius);
    float marchRadius = max(bandRadius.x, max(bandRadius.y, bandRadius.z));
    float contactRadius = min(marchRadius, LILSSRT_CONTACT_SEARCH_RADIUS);
    float firstStep = min(marchRadius, LILSSRT_MIN_STEP_PX / max(c.pixelsPerUnit, LILSSRT_EPSILON));
    float3 bandFade = smoothstep(1.0, 4.0, bandRadius * c.pixelsPerUnit);

    // Self-occlusion guards: lift the ray origin off the surface, ignore sub-precision penetration, and
    // reject hits that do not rise above the *geometric* tangent plane by at least the angle bias. The
    // geometric plane (not the shading normal) is what the depth buffer actually contains, so neighbouring
    // pixels of the same or an adjacent convex triangle can never register as occluders even when the
    // shading normal is tilted by a normal map or by smooth shading on a low-poly mesh.
    float3 P = P0 + Ng * (c.depth * 0.002 + 0.001 * contactRadius);
    float depthBias = c.depth * 0.0002 + 0.0001;
    // A depth sample belongs to a pixel centre, not to the exact point the ray projects to. The
    // resulting position error along the surface normal is at most about half a pixel's world size
    // whatever the viewing angle, so the plane test tolerates one pixel (plus a depth-precision term).
    float pixelWorld = rcp(max(c.pixelsPerUnit, LILSSRT_EPSILON));
    float planeBias = c.depth * 0.0005 + pixelWorld;
    float thickness = max(_LilSSRTSSRTAOThickness, LILSSRT_EPSILON);
    // Guard the hit at its own distance. Moving a band's outer edge must
    // not raise the minimum height or penetration required of an existing hit.
    float3 guardRadius = min(thickness, float3(0.005, 0.015, LILSSRT_CONTACT_SEARCH_RADIUS));
    float2 invBoundary = lilSSRT_InvBandEntryRadii(bandRadius);
    float shortRayRadius = min(contactRadius, max(bandRadius.x, bandRadius.y));
    float rotation = directionNoise * LILSSRT_TWO_PI;

    float3 T;
    float3 B;
    lilSSRT_BuildOrthonormalBasis(N, T, B);

    float3 occlusion = 0.0;
    float3 bent = 0.0;

    LILSSRT_RTAO_LOOP
    for(uint ray = 0u; ray < rayCount; ray++)
    {
        float3 dir = lilSSRT_RTAODirection(ray, rayCount, quadIndex, laneCount, rotation, T, B, N);
        float3 bandHit = 0.0;
        float3 bandHitSum = 0.0;
        float rayStepNoise = vertex ? stepNoise : frac(stepNoise + (float)ray * 0.61803399);
        // Alternate complete short and long marches. Short rays keep their original
        // contact samples while the other directions cover the extended search range.
        float rayRadius = ((ray + quadIndex) & 1u) == 0u ? shortRayRadius : marchRadius;

        const bool batchDepth = !vertex && stepCount <= 4;
        float4 tapDepth = 0.0;
        uint hitMask = 0u;
        if(batchDepth)
        {
            // Issue the independent depth reads together before testing their contributions.
            [unroll] for(int j = 0; j < 4; j++)
            {
                if(j >= stepCount) break;
                float t = lilSSRT_RayStepDistance(j + stepSkip, rayStepNoise, stepCount + stepSkip, firstStep, rayRadius);
                float3 rp = P + dir * t;
                float2 uv = lilSSRT_EyeUVFromViewPos(rp);
                tapDepth[j] = lilSSRT_SampleLinearDepthUV(saturate(uv));
                float penetration = -rp.z - tapDepth[j];
                if(all(uv >= 0.0) && all(uv <= 1.0) && penetration > depthBias && penetration < thickness)
                    hitMask |= 1u << j;
            }
        }
        [branch] if(batchDepth && hitMask == 0u)
        {
            if(computeBentNormal) bent += dir;
            continue;
        }
        LILSSRT_RTAO_LOOP
        for(int stepIndex = 0; stepIndex < stepCount; stepIndex++)
        {
            float t = lilSSRT_RayStepDistance(stepIndex + stepSkip, rayStepNoise, stepCount + stepSkip, firstStep, rayRadius);
            float3 rp = P + dir * t;
            float2 uv = lilSSRT_EyeUVFromViewPos(rp);
            // Keep the ray schedule fixed for quad sharing.
            float inBounds = (all(uv >= 0.0) && all(uv <= 1.0)) ? 1.0 : 0.0;
            float sceneDepth = batchDepth ? tapDepth[stepIndex & 3] : lilSSRT_SampleLinearDepthUV(saturate(uv));
            float penetration = -rp.z - sceneDepth;
            // Samples outside the accepted penetration interval have zero occlusion weight.
            [branch] if(inBounds == 0.0 || penetration <= depthBias || penetration >= thickness) continue;
            float3 H = lilSSRT_ViewPosFromEyeUV(saturate(uv), sceneDepth);
            float3 HP = H - P0;
            float height = dot(HP, Ng);
            float abovePlane = step(planeBias + LILSSRT_RTAO_ANGLE_BIAS * length(HP), height)
                * lilSSRT_OccluderHeightWeight(height, minOccluderHeight, invMinOccluderHeight);
            if(vertex)
            {
                // Reject small occluders independently for each distance band.
                float3 guardDistance = min(max(t, LILSSRT_EPSILON), guardRadius);
                float3 heightWeight = smoothstep(LILSSRT_VERTEX_MIN_OCCLUDER * guardDistance,
                    LILSSRT_VERTEX_MIN_OCCLUDER_FADE * guardDistance, height.xxx);
                float3 penetrationWeight = saturate((penetration - depthBias) / (LILSSRT_VERTEX_HIT_RAMP * guardDistance));
                float3 tNorm = saturate(t / bandRadius);
                float3 occ = heightWeight * penetrationWeight * (1.0 - tNorm * tNorm)
                    * (1.0 - smoothstep(thickness * 0.75, thickness, penetration)) * abovePlane * inBounds;
                occ *= lilSSRT_BandEntry(t, invBoundary);
                bandHit = max(bandHit, occ);
                bandHitSum += occ;
            }
            else
            {
                float penetrationWeight = smoothstep(depthBias, depthBias * 3.0, penetration);
                float occ = penetrationWeight * (1.0 - smoothstep(thickness * 0.75, thickness, penetration))
                    * abovePlane * inBounds;
                float3 tNorm = saturate(t * invBandRadius);
                float3 falloff = 1.0 - tNorm * tNorm;
                if(pixelHigh) falloff *= saturate(3.0 * falloff);
                bandHit = max(bandHit, occ * falloff * lilSSRT_BandEntry(t, invBoundary));
            }
        }

        if(vertex) bandHit = lerp(bandHit, bandHitSum / (float)stepCount, LILSSRT_VERTEX_SOFTNESS);
        occlusion += bandHit;
        [branch] if(computeBentNormal) bent += dir * (1.0 - max(bandHit.x, max(bandHit.y, bandHit.z)));
    }

    LilSSRTAOOutput o;
    // Directions are cosine distributed, so the mean is already the cosine-weighted visibility.
    o.visibility = 1.0 - saturate(occlusion / (float)rayCount * bandFade);
    o.bentNormalVS = N;
    [branch] if(computeBentNormal) o.bentNormalVS = normalize(bent + N * LILSSRT_EPSILON);
    o.normalVS = N;
    o.centerDepth = c.depth;
    o.weight = c.consistency;
    return o;
}
