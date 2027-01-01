#if defined(LIL_TESSELLATION)
    #define LIL_TESSELLATION_INCLUDED
#endif

#if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
    #define GPZ_FORWARD_BASE
#endif

#if (defined(GPZ_FORWARD_BASE) || defined(LIL_PASS_FORWARDADD)) && !defined(LIL_OUTLINE)
    #define GPZ_VERTEX_NORMAL
#endif

#if !defined(LIL_PASS_META)
    #if !defined(GPZ_NO_DENT)
        #define GPZ_USE_DENT
    #endif
    #if !defined(GPZ_NO_TOUCH)
        #define GPZ_USE_TOUCH
    #endif
    #if !defined(GPZ_NO_UZUMORE)
        #define GPZ_USE_UZUMORE
    #endif
    #if !defined(GPZ_NO_SQUISH)
        #define GPZ_USE_SQUISH
    #endif
    #if !defined(GPZ_NO_OCC) && defined(GPZ_FORWARD_BASE)
        #define GPZ_USE_OCC
    #endif
    #if !defined(GPZ_NO_LIGHT) && defined(GPZ_FORWARD_BASE)
        #define GPZ_USE_LIGHT
    #endif
    #if defined(GPZ_REAL) && !defined(GPZ_NO_REAL)
        #define GPZ_USE_REAL
    #endif
#endif

#if defined(GPZ_VERTEX_NORMAL) && defined(GPZ_USE_TOUCH)
    #define GPZ_PIXEL_NORMAL
#endif
#if defined(GPZ_FORWARD_BASE) && (defined(GPZ_USE_DENT) || defined(GPZ_USE_TOUCH))
    #define GPZ_PRESS
#endif
#if defined(GPZ_FORWARD_BASE) && defined(GPZ_USE_SQUISH)
    #define GPZ_SHADE
#endif

#if defined(GPZ_PIXEL_NORMAL)
    #define GPZ_V2F_MEMBER(id0,id1) float4 gpzTouch0 : TEXCOORD##id0; float4 gpzTouch1 : TEXCOORD##id1;
    #define GPZ_VERT_COPY           LIL_V2F_OUT_BASE.gpzTouch0 = gpz_touch0; LIL_V2F_OUT_BASE.gpzTouch1 = float4(gpz_touch1.xyz, gpz_press);
    #define GPZ_IN_TOUCH0(i)        i.gpzTouch0
    #define GPZ_IN_TOUCH1(i)        i.gpzTouch1
    #define GPZ_IN_PRESS(i)         i.gpzTouch1.w
#elif defined(GPZ_PRESS)
    #define GPZ_V2F_MEMBER(id0,id1) float gpzPress : TEXCOORD##id0;
    #define GPZ_VERT_COPY           LIL_V2F_OUT_BASE.gpzPress = gpz_press;
    #define GPZ_IN_TOUCH0(i)        0.0
    #define GPZ_IN_TOUCH1(i)        0.0
    #define GPZ_IN_PRESS(i)         i.gpzPress
#else
    #define GPZ_V2F_MEMBER(id0,id1)
    #define GPZ_VERT_COPY
    #define GPZ_IN_TOUCH0(i)        0.0
    #define GPZ_IN_TOUCH1(i)        0.0
    #define GPZ_IN_PRESS(i)         0.0
#endif

#if defined(GPZ_SHADE)
    #define GPZ_V2F_SHADE(id)       float gpzShade : TEXCOORD##id;
    #define GPZ_VERT_COPY_SHADE     LIL_V2F_OUT_BASE.gpzShade = gpz_shade;
    #define GPZ_IN_SHADE(i)         i.gpzShade
#else
    #define GPZ_V2F_SHADE(id)
    #define GPZ_VERT_COPY_SHADE
    #define GPZ_IN_SHADE(i)         0.0
#endif

#if defined(GPZ_VERTEX_NORMAL) && defined(GPZ_USE_REAL) && defined(GPZ_USE_DENT)
    #define GPZ_REAL_PIXEL_NORMAL
#endif
#if defined(GPZ_REAL_PIXEL_NORMAL)
    #define GPZ_V2F_REAL(id0,id1)   float4 gpzReal0 : TEXCOORD##id0; float3 gpzReal1 : TEXCOORD##id1;
    #define GPZ_VERT_COPY_REAL      LIL_V2F_OUT_BASE.gpzReal0 = gpz_real0; LIL_V2F_OUT_BASE.gpzReal1 = gpz_real1;
    #define GPZ_IN_REAL0(i)         i.gpzReal0
    #define GPZ_IN_REAL1(i)         i.gpzReal1
#else
    #define GPZ_V2F_REAL(id0,id1)
    #define GPZ_VERT_COPY_REAL
    #define GPZ_IN_REAL0(i)         0.0
    #define GPZ_IN_REAL1(i)         0.0
#endif

#if defined(GPZ_VERTEX_NORMAL) && defined(GPZ_USE_REAL)
    #define GPZ_V2F_REST(id)        float3 gpzRest : TEXCOORD##id;
    #define GPZ_VERT_COPY_REST      LIL_V2F_OUT_BASE.gpzRest = gpz_rest;
    #define GPZ_IN_REST(i)          i.gpzRest
    #define GPZ_VERTEX_REST         gpz_rest = float3(input.uv6, input.uv7.x);
#else
    #define GPZ_V2F_REST(id)
    #define GPZ_VERT_COPY_REST
    #define GPZ_IN_REST(i)          0.0
    #define GPZ_VERTEX_REST
#endif

#define GPZ_VERTEX_OS \
    GPZ_VERTEX_REST \
    float3 gpzP = positionOS.xyz; \
    GPZ_RealJet(gpzP, input.normalOS); \
    gpz_press = GPZ_Dent(gpzP, input.normalOS, input.uv0); \
    GPZ_RealKeep(gpzP, input.normalOS); \
    gpz_press = max(gpz_press, GPZ_RealDent(gpzP, input.normalOS, input.uv0)); \
    gpz_press = max(gpz_press, GPZ_RealFollow(gpzP, input.normalOS, input.tangentOS, input.uv6, input.uv7)); \
    gpz_shade = GPZ_Squish(gpzP, input.normalOS, input.uv0); \
    gpz_shade = max(gpz_shade, GPZ_BodyContourSquish(gpzP, input.normalOS, input.uv0)); \
    gpz_shade = max(gpz_shade, GPZ_HeightMapSquish(gpzP, input.normalOS, input.uv0)); \
    gpz_press = max(gpz_press, GPZ_Touch(gpzP, input.normalOS, input.uv0, gpz_touch0, gpz_touch1)); \
    positionOS.xyz = GPZ_Uzumore(gpzP, input.normalOS, uvMain); \
    GPZ_RealSkin(positionOS.xyz, input.normalOS, input.uv6, input.uv7);

static float gpz_press = 0;
static float gpz_shade = 0;
static float4 gpz_touch0 = 0;
static float4 gpz_touch1 = 0;
static float4 gpz_real0 = 0;
static float3 gpz_real1 = 0;
static float3 gpz_rest = 0;

float GPZ_ObjScale()
{
    return length(mul((float3x3)LIL_MATRIX_M, float3(0, 0, 1)));
}

float GPZ_AvatarScale()
{
    return max(_GPZ_AvatarScale * max(_GPZ_BaseScale, 1e-3), 1e-3);
}

float GPZ_SizeScale()
{
    return max(_GPZ_SizeScale, 1e-3);
}

float3 GPZ_AnyTangent(float3 n)
{
    float3 a = abs(n.y) < 0.99 ? float3(0, 1, 0) : float3(1, 0, 0);
    return normalize(cross(a, n));
}

#if defined(GPZ_USE_REAL)
struct GPZRealRod
{
    float3 a;
    float3 b;
    float3 tip;
    float3 dir;
    float  R;
    float2 fade;
};

float GPZ_RealUnit()
{
    return GPZ_AvatarScale() * GPZ_SizeScale();
}

float2 GPZ_RealFadeOf(int part)
{
    float2 f = _GPZ_RealFade.xy;
    if(part != 1 && _GPZ_RealFade.w > 0.0) f = _GPZ_RealFade.zw;
    if(part == 2 && _GPZ_RealFadeH.y > 0.0) f = _GPZ_RealFadeH.xy;
    return f;
}

bool GPZ_RealRodFrom(float4x4 m, int count, out GPZRealRod r)
{
    r.fade    = GPZ_RealFadeOf(1);
    float3   Z   = m._m02_m12_m22;
    float    len = length(Z);

    float u   = GPZ_RealUnit();
    r.dir     = Z / max(len, 1e-6);
    float cl  = min(len, 1.0 * u);
    r.R       = max(min(length(m._m00_m10_m20), 0.12 * u) * _GPZ_RealRadius, 1e-4);
    r.b       = m._m03_m13_m23;
    r.tip     = r.b + r.dir * cl;
    r.a       = r.tip - r.dir * min(r.R, cl * 0.5);
    return _GPZ_RealEnable > 0.5 && _GPZ_RealMode > 0.5 && count > 0 && len >= 0.001;
}

bool GPZ_RealRodB(out GPZRealRod r)
{
    bool ok = GPZ_RealRodFrom(_VRChatContact_Transforms_GPZ_Real[0], asint(_VRChatContact_Data_GPZ_Real[8].y), r);
    r.fade = GPZ_RealFadeOf(0);
    return ok && _GPZ_RealPartB > 0.5;
}

bool GPZ_RealRodT(out GPZRealRod r)
{
    bool ok = GPZ_RealRodFrom(_VRChatContact_Transforms_GPZ_RealT[0], asint(_VRChatContact_Data_GPZ_RealT[8].y), r);
    return ok && _GPZ_RealPartT > 0.5;
}

bool GPZ_RealRodH(out GPZRealRod r)
{
    bool ok = GPZ_RealRodFrom(_VRChatContact_Transforms_GPZ_RealH[0], asint(_VRChatContact_Data_GPZ_RealH[8].y), r);
    r.fade = GPZ_RealFadeOf(2);
    return ok && _GPZ_RealPartH > 0.5;
}

bool GPZ_RealRodAt(int part, out GPZRealRod r)
{
    float4x4 m;
    int   count;
    float use;
    if(part == 0)      { m = _VRChatContact_Transforms_GPZ_Real[0];  count = asint(_VRChatContact_Data_GPZ_Real[8].y);  use = _GPZ_RealPartB; }
    else if(part == 1) { m = _VRChatContact_Transforms_GPZ_RealT[0]; count = asint(_VRChatContact_Data_GPZ_RealT[8].y); use = _GPZ_RealPartT; }
    else               { m = _VRChatContact_Transforms_GPZ_RealH[0]; count = asint(_VRChatContact_Data_GPZ_RealH[8].y); use = _GPZ_RealPartH; }
    bool ok = GPZ_RealRodFrom(m, count, r);
    r.fade = GPZ_RealFadeOf(part);
    return ok && use > 0.5;
}

bool GPZ_RealRod(out GPZRealRod r)
{
    if(GPZ_RealRodB(r)) return true;
    if(GPZ_RealRodT(r)) return true;
    return GPZ_RealRodH(r);
}

bool GPZ_RealLatched()
{
    GPZRealRod r;
    bool b = GPZ_RealRodFrom(_VRChatContact_Transforms_GPZ_RealL[0], asint(_VRChatContact_Data_GPZ_RealL[8].y), r) && _GPZ_RealPartB > 0.5;
    bool t = GPZ_RealRodFrom(_VRChatContact_Transforms_GPZ_RealLT[0], asint(_VRChatContact_Data_GPZ_RealLT[8].y), r) && _GPZ_RealPartT > 0.5;
    bool h = GPZ_RealRodFrom(_VRChatContact_Transforms_GPZ_RealLH[0], asint(_VRChatContact_Data_GPZ_RealLH[8].y), r) && _GPZ_RealPartH > 0.5;
    return b || t || h;
}
#endif

#if defined(GPZ_USE_DENT)
float GPZ_CapsuleStrength(float3 p, float3 n, float3 a, float3 ab, float invAB2, float invR, float sink)
{
    float  t    = saturate(dot(p - a, ab) * invAB2);
    float3 d    = p - (a + ab * t + n * sink);
    float  dist = length(d);
    float  fall = pow(smoothstep(0.0, 1.0, saturate(1.0 - dist * invR)), _GPZ_DentShape);
    float  inside = lerp(_GPZ_DentInside, 1.0, saturate(dot(n, d) / max(dist, 1e-6)));
    return fall * inside;
}

float GPZ_Dent(inout float3 pOS, inout float3 nOS, float2 uv0)
{
#if defined(GPZ_USE_REAL)
    if(_GPZ_RealMode > 0.5) return 0;
#endif
    if(_GPZ_DentEnable < 0.5 || _GPZ_DentOn < 0.5) return 0;

    float  fadeIn = _GPZ_DentFadeIn > 0 ? saturate(_GPZ_Reach * _GPZ_TipN / _GPZ_DentFadeIn) : 1.0;
    if(fadeIn <= 0) return 0;

    float  s  = GPZ_AvatarScale();
    float3 pM = pOS / s;

    float3 a  = _GPZ_Origin.xyz + _GPZ_Axis.xyz * (_GPZ_Reach * _GPZ_TipN);
    float3 ab = -_GPZ_Axis.xyz * _GPZ_Segment;
    float  invAB2 = 1.0 / max(dot(ab, ab), 1e-8);
    float  z    = GPZ_SizeScale();
    float  R    = _GPZ_DentRadius * z;
    float  sink = _GPZ_DentSink * z;

    float3 v = pM - (a + ab * saturate(dot(pM - a, ab) * invAB2));
    float  reach = R + abs(sink);
    if(dot(v, v) > reach * reach) return 0;

    float mask = LIL_SAMPLE_2D_LOD(_GPZ_Mask, lil_sampler_linear_repeat, uv0, 0).r;
    if(mask <= 0.001) return 0;

    float  invR = 1.0 / R;
    float3 n = normalize(nOS);
    float  c = GPZ_CapsuleStrength(pM, n, a, ab, invAB2, invR, sink);
    mask *= fadeIn;
    float  k = mask * _GPZ_DentDepth * z;
    float3 off = -n * (c * k);

#if defined(GPZ_VERTEX_NORMAL)
    if(_GPZ_DentNormal > 0.5 && c > 0)
    {
        float3 t  = GPZ_AnyTangent(n);
        float3 bt = cross(n, t);
        float  e  = _GPZ_DentNormalEps * z;
        float3 pT = pM + t * e;
        float3 pB = pM + bt * e;
        float3 oT = -n * (GPZ_CapsuleStrength(pT, n, a, ab, invAB2, invR, sink) * k);
        float3 oB = -n * (GPZ_CapsuleStrength(pB, n, a, ab, invAB2, invR, sink) * k);
        float3 p0 = pM + off;
        float3 nn = normalize(cross((pT + oT) - p0, (pB + oB) - p0));
        nOS = (dot(nn, n) < 0 ? -nn : nn) * length(nOS);
    }
#endif
    pOS += off * s;
    return c * mask;
}
#else
    #define GPZ_Dent(p, n, uv) 0.0
#endif

#if defined(GPZ_USE_REAL) && defined(GPZ_USE_DENT)
float GPZ_RealSoftMin(float a, float b, float k)
{
    float h = saturate(0.5 + 0.5 * (b - a) / max(k, 1e-6));
    return lerp(b, a, h) - k * h * (1.0 - h);
}

float GPZ_RealAmount(float3 p, float3 n, GPZRealRod rod, float u, out float press)
{
    press = 0;
    float3 ab     = rod.b - rod.a;
    float  invAB2 = 1.0 / max(dot(ab, ab), 1e-8);

    float3 d  = p - (rod.a + ab * saturate(dot(p - rod.a, ab) * invAB2));
    float  h  = dot(n, d);
    float  l  = sqrt(max(dot(d, d) - h * h, 0.0));
    float  Rm = rod.R + _GPZ_RealMargin * u;
    float  Re = Rm + _GPZ_RealSoft * u;
    float  x  = saturate(l / Re);
    float  g  = 1.0 - x * x;
    g *= g;
    float D    = max(_GPZ_RealDepth * u, 1e-5);
    float push = h > 0.0 ? GPZ_RealSoftMin(h + Rm, D, D * 0.25) * g
                         : GPZ_RealSoftMin(max(h + Rm * g, 0.0), D, D * 0.25);
    push = max(push, 0.0);
    float fs = rod.fade.x * u;
    float fe = max(rod.fade.y * u, fs + 1e-3);
    push *= 1.0 - smoothstep(fs, fe, h);
    float3 ax  = ab * sqrt(invAB2);
    float  far = dot(d, ax) * dot(ax, n) / max(sqrt(dot(d, d)), 1e-6);
    push *= 1.0 - smoothstep(0.35, 0.7, far) * smoothstep(0.0, Rm, h);
    press = saturate(push / D);
    return push;
}

float GPZ_RealDentOne(inout float3 pOS, inout float3 nOS, float2 uv0, GPZRealRod rod, bool thigh)
{
    float  u  = GPZ_RealUnit();
    float3 pW = lilTransformOStoWS(pOS);

    float3 ab = rod.b - rod.a;
    float3 v  = pW - (rod.a + ab * saturate(dot(pW - rod.a, ab) / max(dot(ab, ab), 1e-8)));
    float  Re = rod.R + (_GPZ_RealMargin + _GPZ_RealSoft) * u;
    float  fe = max(rod.fade.x, rod.fade.y) * u + 1e-3;
    float  reach2 = Re * Re + fe * fe;
    if(dot(v, v) > reach2) return 0;

    float4 mk  = LIL_SAMPLE_2D_LOD(_GPZ_Mask, lil_sampler_linear_repeat, uv0, 0);
    float mask = thigh ? mk.g : mk.b;
    if(mask <= 0.001) return 0;

    float  len = max(length(nOS), 1e-6);
    float3 nW  = normalize(mul((float3x3)LIL_MATRIX_M, nOS));
    float  press;
    float  k = GPZ_RealAmount(pW, nW, rod, u, press) * mask;
    if(k <= 1e-6) return 0;

#if defined(GPZ_VERTEX_NORMAL)
    if(_GPZ_DentNormal > 0.5)
    {
        float3 t  = GPZ_AnyTangent(nW);
        float3 bt = cross(nW, t);
        float  e  = _GPZ_DentNormalEps * u;
        float3 pT = pW + t * e;
        float3 pB = pW + bt * e;
        float  pr;
        float  kT = GPZ_RealAmount(pT, nW, rod, u, pr) * mask;
        float  kB = GPZ_RealAmount(pB, nW, rod, u, pr) * mask;
        float3 p0 = pW - nW * k;
        float3 nn = normalize(cross((pT - nW * kT) - p0, (pB - nW * kB) - p0));
        nn  = dot(nn, nW) < 0 ? -nn : nn;
        nOS = normalize(mul(nn, (float3x3)LIL_MATRIX_M)) * len;
    }
#endif
    pOS = lilTransformWStoOS(pW - nW * k);
    return press * mask;
}

float GPZ_RealDent(inout float3 pOS, inout float3 nOS, float2 uv0)
{
    if(_GPZ_RealJet > 0.5 && _GPZ_RealJet < 2.5) return 0;
    if(_GPZ_RealEnable < 0.5 || _GPZ_RealMode < 0.5 || _GPZ_RealFollow > 0.5) return 0;
    float press = 0;
    [loop] for(int i = 0; i < 3; i++)
    {
        GPZRealRod rod;
        if(GPZ_RealRodAt(i, rod)) press = max(press, GPZ_RealDentOne(pOS, nOS, uv0, rod, i > 0));
    }
    return press;
}
#else
    #define GPZ_RealDent(p, n, uv) 0.0
#endif

#if defined(GPZ_REAL_PIXEL_NORMAL)
void GPZ_RealKeep(float3 pOS, float3 nOS)
{
    gpz_real0 = 0;
    gpz_real1 = 0;
#if defined(SHADER_API_MOBILE)
    return;
#else
    if((_GPZ_RealJet > 0.5 && _GPZ_RealJet < 2.5) || _GPZ_RealEnable < 0.5 || _GPZ_RealMode < 0.5 || _GPZ_RealFollow > 0.5) return;
    float3 pW = lilTransformOStoWS(pOS);
    float  u  = GPZ_RealUnit();
    float  fe = max(max(max(_GPZ_RealFade.x, _GPZ_RealFade.y), max(_GPZ_RealFade.z, _GPZ_RealFade.w)), max(_GPZ_RealFadeH.x, _GPZ_RealFadeH.y)) * u + 1e-3;
    float  near = 0;
    GPZRealRod rod;
    [unroll] for(int i = 0; i < 3; i++)
    {
        bool ok = i == 0 ? GPZ_RealRodB(rod) : i == 1 ? GPZ_RealRodT(rod) : GPZ_RealRodH(rod);
        float3 ab = rod.b - rod.a;
        float3 v  = pW - (rod.a + ab * saturate(dot(pW - rod.a, ab) / max(dot(ab, ab), 1e-8)));
        float  Re = rod.R + (_GPZ_RealMargin + _GPZ_RealSoft) * u;
        float  reach2 = (Re * Re + fe * fe) * 2.25;
        near = max(near, ok && dot(v, v) <= reach2 ? 1.0 : 0.0);
    }
    gpz_real0 = float4(pW, near);
    gpz_real1 = normalize(mul((float3x3)LIL_MATRIX_M, nOS));
#endif
}

void GPZ_RealPixelNormal(inout lilFragData fd, float4 r0, float3 r1)
{
#if defined(SHADER_API_MOBILE)
    return;
#else
    if(r0.w <= 0 || _GPZ_DentNormal < 0.5) return;
    float3 p  = r0.xyz;
    float3 n  = normalize(r1);
    float  u  = GPZ_RealUnit();
    float4 mk = LIL_SAMPLE_2D_LOD(_GPZ_Mask, lil_sampler_linear_repeat, fd.uv0, 0);
    float3 t  = GPZ_AnyTangent(n);
    float3 bt = cross(n, t);
    float  e  = 0.002 * u;
    float3 k  = 0;
    GPZRealRod rod;
    float pr;
    [unroll] for(int i = 0; i < 3; i++)
    {
        bool  ok   = i == 0 ? GPZ_RealRodB(rod) : i == 1 ? GPZ_RealRodT(rod) : GPZ_RealRodH(rod);
        float mask = i == 0 ? mk.b : mk.g;
        if(ok && mask > 0.001)
        {
            k.x += GPZ_RealAmount(p,          n, rod, u, pr) * mask;
            k.y += GPZ_RealAmount(p + t * e,  n, rod, u, pr) * mask;
            k.z += GPZ_RealAmount(p + bt * e, n, rod, u, pr) * mask;
        }
    }
    float3 nn = n;
    if(any(k > 1e-6))
    {
        float3 q0 = p - n * k.x;
        nn = normalize(cross((p + t * e - n * k.y) - q0, (p + bt * e - n * k.z) - q0));
        nn = dot(nn, n) < 0 ? -nn : nn;
    }
    fd.N = normalize(fd.N + (nn - fd.origN));
    fd.origN = nn;
    fd.ln = dot(fd.L, fd.N);
    fd.nv = saturate(dot(fd.N, fd.V));
    fd.nvabs = abs(dot(fd.N, fd.V));
    fd.uvRim = float2(fd.nvabs, fd.nvabs);
    fd.uvMat = mul(fd.cameraMatrix, fd.N).xy * 0.5 + 0.5;
    fd.reflectionN = fd.N;
    fd.matcapN = fd.N;
    fd.matcap2ndN = fd.N;
#endif
}
#else
    #define GPZ_RealKeep(p, n)
    #define GPZ_RealPixelNormal(fd, r0, r1)
#endif

#if defined(GPZ_USE_REAL)
float3 GPZ_RotateTo(float3 v, float3 a, float3 b)
{
    float c = dot(a, b);
    if(c < -0.9999)
    {
        float3 ax = GPZ_AnyTangent(a);
        return 2.0 * dot(v, ax) * ax - v;
    }
    float3 k = cross(a, b);
    return v * c + cross(k, v) + k * (dot(k, v) / (1.0 + c));
}

void GPZ_RealJet(inout float3 pOS, inout float3 nOS)
{
#if defined(SHADER_API_MOBILE)
    return;
#else
    if(_GPZ_RealJet < 0.5 || _GPZ_RealJet > 2.5) return;
    if(_GPZ_RealJet > 1.5)
    {
        if(GPZ_RealLatched()) pOS = 0;
        return;
    }
    GPZRealRod rod;
    if(!GPZ_RealRod(rod)) return;

    float4x4 J  = _VRChatContact_Transforms_GPZ_RealJ[8];
    float3   jx = J._m00_m10_m20;
    float3   jy = J._m01_m11_m21;
    float3   jz = J._m02_m12_m22;
    if(dot(jx, jx) > 1e-10 && dot(jy, jy) > 1e-10 && dot(jz, jz) > 1e-10)
    {
        float3 v  = lilTransformOStoWS(pOS) - J._m03_m13_m23;
        float3 nW = mul((float3x3)LIL_MATRIX_M, nOS);
        if(_GPZ_RealJetAlign > 0.5)
        {
            float3 d    = _GPZ_RealJetDir.xyz;
            float3 from = normalize(normalize(jx) * d.x + normalize(jy) * d.y + normalize(jz) * d.z);
            v  = GPZ_RotateTo(v, from, rod.dir);
            nW = GPZ_RotateTo(nW, from, rod.dir);
        }
        pOS = lilTransformWStoOS(rod.tip + v);
        nOS = normalize(mul((float3x3)LIL_MATRIX_I_M, nW));
        return;
    }

    if(_GPZ_RealJetAlign > 0.5)
    {
        float3 from = normalize(_GPZ_RealJetDir.xyz);
        float3 to   = normalize(mul((float3x3)LIL_MATRIX_I_M, rod.dir));
        pOS = GPZ_RotateTo(pOS, from, to);
        nOS = GPZ_RotateTo(nOS, from, to);
    }
    pOS += lilTransformWStoOS(rod.tip);
#endif
}
#else
    #define GPZ_RealJet(p, n)
#endif

#if defined(GPZ_USE_REAL) && defined(GPZ_USE_DENT)
float3 GPZ_FollowOct(float v)
{
    float  iy = floor(v / 4096.0);
    float2 o  = float2(v - iy * 4096.0, iy) / 4095.0 * 2.0 - 1.0;
    float3 n  = float3(o, 1.0 - abs(o.x) - abs(o.y));
    float  t  = saturate(-n.z);
    n.xy += float2(n.x >= 0.0 ? -t : t, n.y >= 0.0 ? -t : t);
    return normalize(n);
}

void GPZ_RealFollowStep(float3 s, float3 c, float3 n, float room, GPZRealRod rod, float u, float mask, inout float2 k, out float press)
{
    float pr;
    k.x += GPZ_RealAmount(s - n * k.x, n, rod, u, press) * mask;
    if(_GPZ_RealFollowPress <= 0.0 || room <= 0.0)
    {
        k.y = k.x;
        return;
    }
    float kc = k.y + GPZ_RealAmount(c - n * k.y, n, rod, u, pr) * mask;
    press = max(press, pr);
    k.y = clamp(kc, k.x, k.x + room * _GPZ_RealFollowPress);
}

float GPZ_RealFollow(inout float3 pOS, inout float3 nOS, float4 tangentOS, float2 uv6, float2 uv7)
{
#if defined(SHADER_API_MOBILE)
    return 0;
#else
    if(_GPZ_RealFollow < 0.5 || _GPZ_RealEnable < 0.5 || _GPZ_RealMode < 0.5) return 0;
    float2 mk = saturate(uv7);
    if(max(mk.x, mk.y) <= 0.001) return 0;
    bool  showMask = _GPZ_OccDebug > 7.5 && _GPZ_OccDebug < 8.5;
    float view     = max(mk.y * step(0.5, _GPZ_RealPartB), mk.x * step(0.5, max(_GPZ_RealPartT, _GPZ_RealPartH)));

    float  len = max(length(nOS), 1e-6);
    float3 nW  = normalize(mul((float3x3)LIL_MATRIX_M, nOS));
    float3 tW  = mul((float3x3)LIL_MATRIX_M, tangentOS.xyz);
    tW -= nW * dot(nW, tW);
    float  tl  = length(tW);
    if(tl < 1e-6) return showMask ? view : 0;
    tW /= tl;
    float3 bW  = cross(nW, tW) * (tangentOS.w < 0.0 ? -1.0 : 1.0);
    float3 o   = GPZ_FollowOct(uv6.x);
    float3 sn  = normalize(tW * o.x + bW * o.y + nW * o.z);

    float  u    = GPZ_RealUnit();
    float  gap  = uv6.y * u;
    float  L    = max(_GPZ_RealFollowLayer * u, 1e-5);
    float  g0   = max(gap, 0.0);
    float  Lmin = 0.65 * L;
    float  room = min(g0 * g0 / (g0 + L), max(g0 - Lmin, 0.0));
    float3 c    = lilTransformOStoWS(pOS);
    float3 s    = c - sn * gap;

    float3 t  = GPZ_AnyTangent(sn);
    float3 bt = cross(sn, t);
    float  e  = _GPZ_DentNormalEps * u;
    float2 k0 = 0;
    float2 kT = 0;
    float2 kB = 0;
    float  press = 0;
    float  lift  = 0;
    [loop] for(int i = 0; i < 3; i++)
    {
        GPZRealRod rod;
        float mask = i > 0 ? mk.x : mk.y;
        if(GPZ_RealRodAt(i, rod) && mask > 0.001)
        {
            float pr;
            float3 rab = rod.b - rod.a;
            float3 rv  = s - (rod.a + rab * saturate(dot(s - rod.a, rab) / max(dot(rab, rab), 1e-8)));
            float  Re  = rod.R + (_GPZ_RealMargin + _GPZ_RealSoft) * u;
            lift = max(lift, (1.0 - smoothstep(Re, Re + 0.02 * u, length(rv))) * mask);
            GPZ_RealFollowStep(s, c, sn, room, rod, u, mask, k0, pr);
            press = max(press, pr * mask);
#if defined(GPZ_VERTEX_NORMAL)
            GPZ_RealFollowStep(s + t * e,  c + t * e,  sn, room, rod, u, mask, kT, pr);
            GPZ_RealFollowStep(s + bt * e, c + bt * e, sn, room, rod, u, mask, kB, pr);
#endif
        }
    }
    float3 k = float3(k0.y, kT.y, kB.y);
    lift *= max(Lmin - g0, 0.0) * smoothstep(-0.0005 * u, 0.0, gap);
    if(k.x <= 1e-6 && lift <= 1e-6) return showMask ? view : 0;

#if defined(GPZ_VERTEX_NORMAL)
    if(_GPZ_DentNormal > 0.5)
    {
        float3 q0 = -sn * k.x;
        float3 nn = normalize(cross((t * e - sn * k.y) - q0, (bt * e - sn * k.z) - q0));
        nn  = dot(nn, sn) < 0 ? -nn : nn;
        nOS = normalize(mul(GPZ_RotateTo(nW, sn, nn), (float3x3)LIL_MATRIX_M)) * len;
    }
#endif
    pOS = lilTransformWStoOS(c - sn * (k.x - lift));
    return showMask ? view : press;
#endif
}
#else
    #define GPZ_RealFollow(p, n, t, a, b) 0.0
#endif

#if defined(GPZ_USE_SQUISH)
float GPZ_SmoothMax0(float x, float k)
{
    if(k <= 1e-5) return max(x, 0.0);
    float h = saturate(0.5 + 0.5 * x / k);
    return x * h + k * h * (1.0 - h);
}

struct GPZSquishFrame
{
    float3 o;
    float3 X;
    float3 Y;
    float3 Z;
    float  unit;
};

GPZSquishFrame GPZ_SquishFrameOf(float4x4 m, float4 data, float3 posOS, float3 xOS, float3 zOS)
{
    GPZSquishFrame f;
    if(asint(data.y) > 0 && m._m33 > 0.5)
    {
        f.o = m._m03_m13_m23;
        f.X = m._m00_m10_m20;
        f.Y = m._m01_m11_m21;
        f.Z = m._m02_m12_m22;
        f.unit = max(length(f.Z), 1e-5);
    }
    else
    {
        float sA = max(_GPZ_AvatarScale, 1e-3);
        f.unit = max(_GPZ_SquishUnit * sA * GPZ_ObjScale(), 1e-5);
        f.o = lilTransformOStoWS(posOS * sA);
        float3 x = normalize(mul((float3x3)LIL_MATRIX_M, xOS));
        float3 z = normalize(mul((float3x3)LIL_MATRIX_M, zOS));
        f.X = x * f.unit;
        f.Z = z * f.unit;
        f.Y = cross(z, x) * f.unit;
    }
    return f;
}

void GPZ_SquishPush(inout float3 pW, inout float3 nW, float mask, float u, float3 D, float over, float d, float3 lat, float r, float size, float w, float depth, float facing, inout float press, inout float shade)
{
    float fall  = max(_GPZ_SquishFalloff * u, 0.0);
    float k     = saturate(_GPZ_SquishStrength) * w * mask;
    k *= 1.0 - smoothstep(depth, depth * 1.25, d);
    k *= lerp(1.0, smoothstep(0.0, 0.4, dot(nW, D)), facing);
    if(k <= 0) return;
    float limit = max(_GPZ_SquishMax * u, 1e-5);
    k *= 1.0 - smoothstep(limit, limit * 1.5, over);
    float s     = GPZ_SmoothMax0(over, fall);
    float layer = _GPZ_SquishLayer * u * exp(-s / (0.03 * u)) * saturate(s / (0.005 * u));
    float push  = min((s + layer) * k, limit);
    if(push <= 1e-6) return;

    float3 off = -D * push;
    if(r > 1e-5) off += (lat / r) * (push * _GPZ_SquishSpread * saturate(r / (size * 0.3)));
#if defined(GPZ_VERTEX_NORMAL)
    nW = normalize(lerp(nW, D, saturate(0.5 + 0.5 * over / max(fall, 1e-4)) * k));
#endif
    pW += off;
    press = max(press, saturate(push / limit));
    if(_GPZ_SquishShade > 0) shade = max(shade, saturate(push / (_GPZ_SquishShade * u)));
}

float4x4 GPZ_SquishGlassPreview(GPZSquishFrame f, float4 local, float4 ray, float3 dirL, float press)
{
    float3 o = f.o + f.X * local.x + f.Y * local.y + f.Z * local.z;
    float3 D = normalize(f.X * dirL.x + f.Y * dirL.y + f.Z * dirL.z);
    float4x4 G = 0;
    G._m00_m10_m20 = normalize(f.X);
    G._m01_m11_m21 = normalize(f.Y);
    G._m02_m12_m22 = D;
    G._m03_m13_m23 = o + D * (max(max((1.0 - saturate(press)) * ray.x, ray.y), 0.001) * f.unit);
    G._m33 = 1;
    return G;
}

#define GPZ_SQUISH_FIND_GLASS(NAME, G, found) \
{ \
    int gn = clamp(asint(_VRChatContact_Data_##NAME[8].y), 0, 8); \
    [unroll] for(int gi = 0; gi < 8; gi++) \
    { \
        if(!found && gi < gn && (asuint(_VRChatContact_Data_##NAME[gi].y) & 2u) != 0u) \
        { \
            G = _VRChatContact_Transforms_##NAME[gi]; \
            found = true; \
        } \
    } \
}

float GPZ_Squish(inout float3 pOS, inout float3 nOS, float2 uv0)
{
    if(_GPZ_SquishEnable < 0.5) return 0;
    float modeRaw = _GPZ_SquishMode;
    bool  glassOut = modeRaw > 4.5;
    float mode = glassOut ? modeRaw - 4.0 : modeRaw;
    bool  all  = mode < 0.5;
    bool  mA   = all || abs(mode - 2.0) < 0.5;
    bool  mB   = all || abs(mode - 3.0) < 0.5;
    bool  mC   = all || abs(mode - 4.0) < 0.5;
    bool glass = !all && mode > 1.5 && glassOut;
    bool rayOn = all || !glassOut;
    bool a = rayOn && mA && _GPZ_SquishRay.w  > 0.5 && _GPZ_SquishDist  < 0.999;
    bool b = rayOn && mB && _GPZ_SquishRayB.w > 0.5 && _GPZ_SquishDistB < 0.999;
    bool c = rayOn && mC && _GPZ_SquishRayD.w > 0.5 && _GPZ_SquishDistD < 0.999;
    bool gA = glass && mA && _GPZ_SquishRay.w  > 0.5;
    bool gB = glass && mB && _GPZ_SquishRayB.w > 0.5;
    bool gC = glass && mC && _GPZ_SquishRayD.w > 0.5;
    float gpv = _GPZ_SquishGlass.w;
    bool pA = all && gpv >  0.001 && _GPZ_SquishRay.w  > 0.5;
    bool pB = all && gpv < -0.001 && _GPZ_SquishRayB.w > 0.5;
    if(!(a || b || c || gA || gB || gC || pA || pB)) return 0;

    float mask = LIL_SAMPLE_2D_LOD(_GPZ_Mask, lil_sampler_linear_repeat, uv0, 0).r;
    if(mask <= 0.001) return 0;

    float3 pW  = lilTransformOStoWS(pOS);
    float  len = max(length(nOS), 1e-6);
    float3 nW  = normalize(mul((float3x3)LIL_MATRIX_M, nOS));
    float  press = 0;
    float  shade = 0;

    GPZSquishFrame fC = (GPZSquishFrame)0;
    GPZSquishFrame fH = (GPZSquishFrame)0;
    if(a || gA || pA) fC = GPZ_SquishFrameOf(_VRChatContact_Transforms_GPZ_SqC[8], _VRChatContact_Data_GPZ_SqC[8], _GPZ_SquishChestPos.xyz, _GPZ_SquishChestX.xyz, _GPZ_SquishChestZ.xyz);
    if(b || c || gB || gC || pB) fH = GPZ_SquishFrameOf(_VRChatContact_Transforms_GPZ_SqH[8], _VRChatContact_Data_GPZ_SqH[8], _GPZ_SquishHipPos.xyz, _GPZ_SquishHipX.xyz, _GPZ_SquishHipZ.xyz);
    float4x4 GC = 0;
    float4x4 GH = 0;
    bool foundC = false;
    bool foundH = false;
    if(gA) GPZ_SQUISH_FIND_GLASS(GPZ_SqC, GC, foundC)
    if(gB || gC) GPZ_SQUISH_FIND_GLASS(GPZ_SqH, GH, foundH)

    [loop] for(int si = 0; si < 7; si++)
    {
        bool   on      = false;
        bool   isGlass = false;
        bool   preview = false;
        float4 local   = _GPZ_SquishLocal;
        float4 ray     = _GPZ_SquishRay;
        float3 dirL    = float3(0, 0, 1);
        float  ratio   = 0;
        float  facing  = 0;
        float  pv      = 0;
        float4x4 G     = 0;
        if(si == 0)      { on = a; ratio = _GPZ_SquishDist; }
        else if(si == 1) { on = gA && foundC; isGlass = true; G = GC; }
        else if(si == 2) { on = pA; isGlass = true; preview = true; pv = gpv; }
        else if(si == 3) { on = b; local = _GPZ_SquishLocalB; ray = _GPZ_SquishRayB; dirL = float3(0, 0, -1); ratio = _GPZ_SquishDistB; }
        else if(si == 4) { on = c; local = _GPZ_SquishLocalD; ray = _GPZ_SquishRayD; dirL = float3(0, -1, 0); ratio = _GPZ_SquishDistD; facing = 1.0; }
        else if(si == 5)
        {
            on = (gB || gC) && foundH; isGlass = true; G = GH;
            if(gB) { local = _GPZ_SquishLocalB; ray = _GPZ_SquishRayB; }
            else   { local = _GPZ_SquishLocalD; ray = _GPZ_SquishRayD; facing = 1.0; }
        }
        else { on = pB; isGlass = true; preview = true; local = _GPZ_SquishLocalB; ray = _GPZ_SquishRayB; dirL = float3(0, 0, -1); pv = -gpv; }
        if(!on) continue;

        GPZSquishFrame f = fC;
        if(si >= 3) f = fH;
        if(preview) G = GPZ_SquishGlassPreview(f, local, ray, dirL, pv);

        float  u = f.unit;
        float3 o = f.o + f.X * local.x + f.Y * local.y + f.Z * local.z;
        float3 v = pW - o;
        float3 D;
        float  d;
        float  over;
        float  size;
        float  w;
        if(isGlass)
        {
            float3 g  = G._m03_m13_m23;
            float3 gx = normalize(G._m00_m10_m20);
            float3 gy = normalize(G._m01_m11_m21);
            float3 n  = normalize(G._m02_m12_m22);
            float  s0 = dot(o - g, n);
            D    = s0 >= 0 ? -n : n;
            d    = dot(v, D);
            over = d - (max(abs(s0) - _GPZ_SquishGlass.z * u, ray.y * u) + _GPZ_SquishBias * u);
            float3 q    = pW - g;
            float  hx   = max(_GPZ_SquishGlass.x * u, 1e-4);
            float  hy   = max(_GPZ_SquishGlass.y * u, 1e-4);
            float  edge = 0.02 * u;
            w    = (1.0 - smoothstep(hx - edge, hx, abs(dot(q, gx)))) * (1.0 - smoothstep(hy - edge, hy, abs(dot(q, gy))));
            size = min(hx, hy);
        }
        else
        {
            D    = (f.X * dirL.x + f.Y * dirL.y + f.Z * dirL.z) / u;
            d    = dot(v, D);
            over = d - (max(ratio * ray.x, ray.y) + _GPZ_SquishBias) * u;
            size = max(ray.z * u, 1e-4);
            float3 latR = v - D * d;
            w    = 1.0 - smoothstep(size * 0.7, size, length(latR));
        }
        if(over <= -max(_GPZ_SquishFalloff * u, 0.0)) continue;
        if(w <= 0) continue;
        float3 lat = v - D * d;
        GPZ_SquishPush(pW, nW, mask, u, D, over, d, lat, length(lat), size, w, max(local.w * u, 1e-4), facing, press, shade);
    }
    if(press <= 0) return 0;

    pOS = lilTransformWStoOS(pW);
#if defined(GPZ_VERTEX_NORMAL)
    nOS = normalize(mul(nW, (float3x3)LIL_MATRIX_M)) * len;
#endif
    return shade;
}

float GPZ_BodyCapSMin(float a, float b, float k)
{
    float h = saturate(0.5 + 0.5 * (b - a) / max(k, 1e-4));
    return lerp(b, a, h) - k * h * (1.0 - h);
}

float GPZ_BodyCapSDF(float3 p, int capCount, float smoothK)
{
    float d = 1e4;
    [loop] for (int i = 0; i < 8; i++)
    {
        if (i >= capCount) break;
        float3 a = _GPZ_BodyCapA[i].xyz;
        float3 b = _GPZ_BodyCapB[i].xyz;
        float  r = _GPZ_BodyCapB[i].w;
        float3 pa = p - a;
        float3 ba = b - a;
        float  h = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6));
        float  di = length(pa - ba * h) - r;
        d = (i == 0) ? di : GPZ_BodyCapSMin(d, di, smoothK);
    }
    return d;
}

float GPZ_BodyContourSquish(inout float3 pOS, inout float3 nOS, float2 uv0)
{
    int capCount = clamp((int)round(_GPZ_BodyCapParams.x), 0, 8);
    if (capCount <= 0) return 0;

    float mask = LIL_SAMPLE_2D_LOD(_GPZ_Mask, lil_sampler_linear_repeat, uv0, 0).r;
    if (mask <= 0.001) return 0;

    float soft = max(_GPZ_BodyCapParams.y, 0.004);
    float smoothK = max(_GPZ_BodyCapParams.z, 0.005);
    float maxSpread = max(_GPZ_BodyCapParams.w, 0.0);
    float spreadGain = _GPZ_BodyCapSpread.x;
    float normalBlend = saturate(_GPZ_BodyCapSpread.y);
    float shadeDepth = max(_GPZ_BodyCapSpread.z, 0.005);
    float breastMidX = _GPZ_BodyCapSpread.w;

    float3 pW = lilTransformOStoWS(pOS);
    float  d0 = GPZ_BodyCapSDF(pW, capCount, smoothK);
    float  pen = -d0;
    if (pen <= -soft) return 0;

    float  e = 0.0025;
    float3 grad = float3(
        GPZ_BodyCapSDF(pW + float3(e, 0, 0), capCount, smoothK) - GPZ_BodyCapSDF(pW - float3(e, 0, 0), capCount, smoothK),
        GPZ_BodyCapSDF(pW + float3(0, e, 0), capCount, smoothK) - GPZ_BodyCapSDF(pW - float3(0, e, 0), capCount, smoothK),
        GPZ_BodyCapSDF(pW + float3(0, 0, e), capCount, smoothK) - GPZ_BodyCapSDF(pW - float3(0, 0, e), capCount, smoothK));
    float  gLen = length(grad);
    float3 N = (gLen > 1e-5) ? (grad / gLen) : float3(0, 0, -1);

    // Zero-bias C1 monotonic contact hinge: 0 for pen <= -soft, quadratic ramp on [-soft,+soft], exact pen for pen >= +soft (0mm phantom air gap!)
    float smoothPen = (pen >= soft) ? pen : ((pen + soft) * (pen + soft) / (4.0 * soft));
    float push = smoothPen * mask;
    if (push <= 1e-6) return 0;

    // Gentle, anatomically capped per-breast tangent-plane flesh spread wrapping along partner's body contour
    float3 pNew = pW + N * push;
    if (maxSpread > 1e-5 && spreadGain > 1e-5)
    {
        float dxMid = pW.x - breastMidX;
        float sideFrac = saturate(abs(dxMid) / 0.045) * (dxMid >= 0.0 ? 1.0 : -1.0);
        float3 prefDir = float3(sideFrac * 0.88, 0.30, 0.0);
        float3 tang = prefDir - N * dot(prefDir, N);
        float  tLen = length(tang);
        if (tLen > 1e-4)
        {
            float spreadMag = maxSpread * tanh((push * spreadGain) / maxSpread) * mask;
            pNew += (tang / tLen) * spreadMag;
            // Safety tangent projection so tangential wrap stays strictly outside curved partner surface
            float d2 = GPZ_BodyCapSDF(pNew, capCount, smoothK);
            if (d2 < 0.0) pNew += N * (-d2 * mask);
        }
    }

    pOS = lilTransformWStoOS(pNew);
#if defined(GPZ_VERTEX_NORMAL)
    float  len = max(length(nOS), 1e-6);
    float3 nW = normalize(mul((float3x3)LIL_MATRIX_M, nOS));
    float  contact01 = saturate(push / max(soft * 1.6, 1e-4));
    nW = normalize(lerp(nW, -N, contact01 * normalBlend * mask));
    nOS = normalize(mul(nW, (float3x3)LIL_MATRIX_M)) * len;
#endif
    return saturate(push / shadeDepth) * mask;
}

float3 GPZ_SampleHMapTile(float2 localUV, float frameIdx)
{
    float cols = max(_GPZ_HeightMapTile.x, 1.0);
    float rows = max(_GPZ_HeightMapTile.y, 1.0);
    float fi = floor(frameIdx + 0.5);
    float col = fmod(fi, cols);
    float row = floor(fi / cols);
    float padU = 0.5 * _GPZ_HeightMapTile2.y * cols;
    float padV = 0.5 * _GPZ_HeightMapTile2.z * rows;
    float2 uvc = clamp(localUV, float2(padU, padV), float2(1.0 - padU, 1.0 - padV));
    float2 atlasUV = (float2(col, row) + uvc) / float2(cols, rows);
    return LIL_SAMPLE_2D_LOD(_GPZ_HeightMapTex, lil_sampler_linear_repeat, atlasUV, 0).rgb;
}

float3 GPZ_SampleHMap(float2 localUV)
{
    float3 s0 = GPZ_SampleHMapTile(localUV, _GPZ_HeightMapTile.z);
    float frac = _GPZ_HeightMapTile2.x;
    if (frac > 1e-4)
    {
        float3 s1 = GPZ_SampleHMapTile(localUV, _GPZ_HeightMapTile.w);
        return lerp(s0, s1, frac);
    }
    return s0;
}

float GPZ_HeightMapSquish(inout float3 pOS, inout float3 nOS, float2 uv0)
{
    if (_GPZ_HeightMapParams.x < 0.5) return 0;

    float mask = LIL_SAMPLE_2D_LOD(_GPZ_Mask, lil_sampler_linear_repeat, uv0, 0).r;
    if (mask <= 0.001) return 0;

    float3 pW = lilTransformOStoWS(pOS);
    float3 pL = mul(_GPZ_HeightMapW2L, float4(pW, 1.0)).xyz;

    float2 luv = float2(
        (pL.x - _GPZ_HeightMapBounds.x) * _GPZ_HeightMapBounds.z,
        (pL.z - _GPZ_HeightMapBounds.y) * _GPZ_HeightMapBounds.w);
    if (luv.x <= 0.0 || luv.x >= 1.0 || luv.y <= 0.0 || luv.y >= 1.0) return 0;

    float3 s = GPZ_SampleHMap(luv);
    float occ = s.z;
    float edgeW = smoothstep(0.15, 0.85, occ);
    if (edgeW <= 1e-4) return 0;

    float topY = s.x / max(occ, 1e-4);
    float botY = s.y / max(occ, 1e-4);
    if (pL.y < botY - 0.035) return 0;

    float soft = max(_GPZ_HeightMapParams.y, 0.001);
    float pen = topY - pL.y;
    if (pen <= -soft) return 0;

    float smoothPen = (pen >= soft) ? pen : ((pen + soft) * (pen + soft) / (4.0 * soft));
    float push = smoothPen * edgeW * mask;
    if (push <= 1e-6) return 0;

    float du = 0.012 * _GPZ_HeightMapBounds.z;
    float dv = 0.012 * _GPZ_HeightMapBounds.w;
    float3 sxP = GPZ_SampleHMap(luv + float2(du, 0.0));
    float3 sxM = GPZ_SampleHMap(luv - float2(du, 0.0));
    float3 szP = GPZ_SampleHMap(luv + float2(0.0, dv));
    float3 szM = GPZ_SampleHMap(luv - float2(0.0, dv));
    float hxP = sxP.z > 0.25 ? (sxP.x / sxP.z) : topY;
    float hxM = sxM.z > 0.25 ? (sxM.x / sxM.z) : topY;
    float hzP = szP.z > 0.25 ? (szP.x / szP.z) : topY;
    float hzM = szM.z > 0.25 ? (szM.x / szM.z) : topY;
    float dhdx = clamp((hxP - hxM) / 0.024, -1.2, 1.2);
    float dhdz = clamp((hzP - hzM) / 0.024, -1.2, 1.2);
    float3 NL = normalize(float3(-dhdx, 1.0, -dhdz));

    float3 pNewL = pL;
    pNewL.y += push;

    float maxSpread = max(_GPZ_HeightMapParams.z, 0.0);
    float spreadGain = _GPZ_HeightMapParams.w;
    if (maxSpread > 1e-5 && spreadGain > 1e-5)
    {
        float dxMid = pW.x - _GPZ_HeightMapParams2.z;
        float sideFrac = saturate(abs(dxMid) / 0.045) * (dxMid >= 0.0 ? 1.0 : -1.0);
        float3 prefDirL = float3(sideFrac * 0.90, 0.0, 0.0);
        float3 tangL = prefDirL - NL * dot(prefDirL, NL);
        float tLen = length(tangL);
        if (tLen > 1e-4)
        {
            float spreadMag = maxSpread * tanh((push * spreadGain) / maxSpread) * edgeW * mask;
            pNewL += (tangL / tLen) * spreadMag;
            float2 luv2 = float2(
                (pNewL.x - _GPZ_HeightMapBounds.x) * _GPZ_HeightMapBounds.z,
                (pNewL.z - _GPZ_HeightMapBounds.y) * _GPZ_HeightMapBounds.w);
            if (luv2.x > 0.0 && luv2.x < 1.0 && luv2.y > 0.0 && luv2.y < 1.0)
            {
                float3 s2 = GPZ_SampleHMap(luv2);
                if (s2.z > 0.25)
                {
                    float topY2 = s2.x / s2.z;
                    if (pNewL.y < topY2) pNewL.y = lerp(pNewL.y, topY2, mask * smoothstep(0.25, 0.70, s2.z));
                }
            }
        }
    }

    float3 pNewW = mul(_GPZ_HeightMapL2W, float4(pNewL, 1.0)).xyz;
    pOS = lilTransformWStoOS(pNewW);
#if defined(GPZ_VERTEX_NORMAL)
    float  len = max(length(nOS), 1e-6);
    float3 nW = normalize(mul((float3x3)LIL_MATRIX_M, nOS));
    float3 NW = normalize(mul((float3x3)_GPZ_HeightMapL2W, NL));
    float  contact01 = saturate(push / max(soft * 2.0, 1e-4));
    nW = normalize(lerp(nW, -NW, contact01 * saturate(_GPZ_HeightMapParams2.x) * edgeW * mask));
    nOS = normalize(mul(nW, (float3x3)LIL_MATRIX_M)) * len;
#endif
    return saturate(push / max(_GPZ_HeightMapParams2.y, 0.005)) * mask;
}
#else
    #define GPZ_Squish(p, n, uv) 0.0
    #define GPZ_BodyContourSquish(p, n, uv) 0.0
    #define GPZ_HeightMapSquish(p, n, uv) 0.0
#endif

#if defined(GPZ_USE_TOUCH)
#define GPZ_TOUCH_MAX 8
#define GPZ_TOUCH_INSIDE 0.8

struct GPZTouchShape
{
    float3 c;
    float  R;
};

GPZTouchShape GPZ_TouchShape(float4x4 m, float radius)
{
    GPZTouchShape s;
    s.c = m._m03_m13_m23;
    s.R = max(radius, 1e-4);
    return s;
}

float GPZ_TouchUnit()
{
    return GPZ_AvatarScale() * GPZ_SizeScale();
}

bool GPZ_TouchNear(float3 p, float reach, out int nO, out int nS)
{
    nO = clamp(asint(_VRChatContact_Data_GPZ_Touch[GPZ_TOUCH_MAX].y), 0, GPZ_TOUCH_MAX);
    nS = clamp(asint(_VRChatContact_Data_GPZ_TouchSelf[GPZ_TOUCH_MAX].y), 0, GPZ_TOUCH_MAX);
    if(nO + nS <= 0) return false;
    float3 rc = nO > 0 ? _VRChatContact_Transforms_GPZ_Touch[GPZ_TOUCH_MAX]._m03_m13_m23 : _VRChatContact_Transforms_GPZ_TouchSelf[GPZ_TOUCH_MAX]._m03_m13_m23;
    float3 v  = p - rc;
    return dot(v, v) <= reach * reach;
}

void GPZ_TouchOne(GPZTouchShape s, float3 p, float3 n, inout float keep)
{
    float3 v = p - s.c;
    float  d = length(v);
    if(d >= s.R) return;
    float fall   = smoothstep(0.0, 1.0, 1.0 - d / s.R);
    fall *= sqrt(fall);
    float inside = lerp(GPZ_TOUCH_INSIDE, 1.0, saturate(dot(n, v) / max(d, 1e-6)));
    keep *= 1.0 - fall * inside;
}

float3 GPZ_TouchOffset3(float3 p0, float3 p1, float3 p2, bool three, float3 n, int nO, int nS, float u, out float press, out float near)
{
    float radius = max(_GPZ_TouchRadius * u, 1e-4);
    float depth  = max(_GPZ_TouchDepth * u, 0.0);
    float nearExtra = depth + 0.02 * u;
    float3 keep = 1.0;
    near = 0.0;
    int count = nO + nS;
    [loop] for(int j = 0; j < count; j++)
    {
        bool   other = j < nO;
        int    i     = other ? j : j - nO;
        GPZTouchShape sh = GPZ_TouchShape(other ? _VRChatContact_Transforms_GPZ_Touch[i] : _VRChatContact_Transforms_GPZ_TouchSelf[i], radius);
        float3 vn = p0 - sh.c;
        float  nb = sh.R + nearExtra;
        if(dot(vn, vn) <= nb * nb) near = 1.0;
        GPZ_TouchOne(sh, p0, n, keep.x);
        if(three)
        {
            GPZ_TouchOne(sh, p1, n, keep.y);
            GPZ_TouchOne(sh, p2, n, keep.z);
        }
    }
    press = 1.0 - keep.x;
    return -depth * (1.0 - keep);
}

float GPZ_TouchReach(float u)
{
    return (_GPZ_TouchRange + _GPZ_TouchRadius) * u;
}

float GPZ_Touch(inout float3 pOS, float3 nOS, float2 uv0, out float4 t0, out float4 t1)
{
    t0 = 0; t1 = 0;
    if(_GPZ_TouchEnable < 0.5 || _GPZ_TouchDepth <= 0) return 0;
    float3 pW = lilTransformOStoWS(pOS);
    float  u  = GPZ_TouchUnit();
    int nO; int nS;
    if(!GPZ_TouchNear(pW, GPZ_TouchReach(u), nO, nS)) return 0;

    float3 nW = normalize(mul((float3x3)LIL_MATRIX_M, nOS));
    float  press, near;
    float3 off = GPZ_TouchOffset3(pW, pW, pW, false, nW, nO, nS, u, press, near);
    t0 = float4(pW, near);
    t1 = float4(nW, 0);
    if(abs(off.x) < 1e-6) return 0;

    float mask = LIL_SAMPLE_2D_LOD(_GPZ_TouchMask, lil_sampler_linear_repeat, uv0, 0).r;
    if(mask <= 0.001) return 0;
    off   *= mask;
    press *= mask;

    pOS = lilTransformWStoOS(pW + nW * off.x);
    return press;
}
#else
    #define GPZ_Touch(p, n, uv, t0, t1) 0.0
#endif

#if defined(GPZ_PIXEL_NORMAL)
    void GPZ_TouchPixelNormal(inout lilFragData fd, float4 t0, float4 t1)
    {
    #if defined(SHADER_API_MOBILE)
        return;
    #else
        if(t0.w <= 0 || _GPZ_TouchEnable < 0.5 || _GPZ_TouchDepth <= 0) return;
        float3 p = t0.xyz;
        float3 n = normalize(t1.xyz);
        float  u = GPZ_TouchUnit();
        int nO; int nS;
        if(!GPZ_TouchNear(p, GPZ_TouchReach(u), nO, nS)) return;

        float mask = LIL_SAMPLE_2D_LOD(_GPZ_TouchMask, lil_sampler_linear_repeat, fd.uv0, 0).r;

        float3 t  = GPZ_AnyTangent(n);
        float3 bt = cross(n, t);
        float  e  = max(_GPZ_TouchNormalEps * u, 1e-5);
        float  press, near;
        float3 off = GPZ_TouchOffset3(p, p + t * e, p + bt * e, true, n, nO, nS, u, press, near) * mask;

        float3 nn = n;
        if(any(abs(off) > 1e-6))
        {
            float3 q0 = p + n * off.x;
            nn = normalize(cross((p + t * e + n * off.y) - q0, (p + bt * e + n * off.z) - q0));
            nn = dot(nn, n) < 0 ? -nn : nn;
        }
        float3 bent = fd.origN;
        fd.N = normalize(fd.N + (nn - bent));
        fd.origN = nn;
        fd.ln = dot(fd.L, fd.N);
        fd.nv = saturate(dot(fd.N, fd.V));
        fd.nvabs = abs(dot(fd.N, fd.V));
        fd.uvRim = float2(fd.nvabs, fd.nvabs);
        fd.uvMat = mul(fd.cameraMatrix, fd.N).xy * 0.5 + 0.5;
        fd.reflectionN = fd.N;
        fd.matcapN = fd.N;
        fd.matcap2ndN = fd.N;
    #endif
    }
#else
    #define GPZ_TouchPixelNormal(fd, t0, t1)
#endif

// Based on UzumoreShader (jp.sigmal00.uzumore-shader 1.0.20) calcIntrudePos
// MIT License, Copyright (c) 2023 sigmal00 — https://github.com/sigmal00
// 変更点: _UzumoreAmount <= 0 で早期 return、マスクは lil_sampler_linear_repeat で読む（サンプラーを増やさない）
#if defined(GPZ_USE_UZUMORE)
float3 GPZ_Uzumore(float3 pos, float3 normalOS, float2 uv)
{
#if defined(SHADER_API_MOBILE)
    return pos;
#else
    if(_UzumoreAmount <= 0) return pos;

    const float3 wnormal = lilTransformDirOStoWS(normalOS, true);
    const float3 wpos = lilTransformOStoWS(pos);

    const float3 camDir = -LIL_MATRIX_V._m20_m21_m22;
    const float3 camPos = _WorldSpaceCameraPos;
    const float near = _ProjectionParams.y;

    const float maxBias = _UzumoreBias;
    const float d = dot(wpos - camPos, normalize(-camDir)) + (near + maxBias);

    [branch] if(d > 0.0f && dot(camDir, wnormal) < -0.2)
    {
        const float maxAmount = _UzumoreAmount * LIL_SAMPLE_2D_LOD(_UzumoreMask, lil_sampler_linear_repeat, uv, 0).r;
        const float intrudeAmount = min(d, maxAmount);
        if(intrudeAmount > 0.0f)
        {
            const float biasRate = min(1.0f, intrudeAmount / max(maxAmount, 0.00001));
            const float bias = maxBias * biasRate;
            pos = lilTransformWStoOS(wpos + (intrudeAmount - bias) * camDir);
        }
    }

    return pos;
#endif
}
#else
    #define GPZ_Uzumore(p, n, uv) (p)
#endif

#if defined(GPZ_USE_OCC)
    static float gpz_vis = 1;
    // トゥーン陰影に混ぜる用: 0 = そのまま、1 = 1 影の境界まで、それより上 = さらに暗い側へ。
    static float gpz_toon = 0;
    // 影の量の引き伸ばし（旧「強さ 3」相当）と、標準の境界 0.5・ぼかし 0.1 で 1 影に届く量。
    static const float GPZ_TOON_AO_GAIN = 3.0;
    static const float GPZ_TOON_REACH = 0.55;
    static float gpz_ao = 1;
    static float gpz_cs = 1;
    static float gpz_rod = 1;
    static float gpz_depthState = 0;
    static float gpz_fade = 1;

    #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED) || defined(UNITY_SINGLE_PASS_STEREO)
        #define GPZ_EYE_INDEX ((float)unity_StereoEyeIndex)
    #else
        #define GPZ_EYE_INDEX 0.0
    #endif

    float2 GPZ_ClipToPixel(float4 c, bool flipY)
    {
        float2 uv = c.xy / c.w * 0.5 + 0.5;
        if(flipY) uv.y = 1.0 - uv.y;
        return uv * LIL_SCREENPARAMS.xy;
    }

    float2 GPZ_CenterCorrection(float4 cC, float2 fragPx, out bool flipY)
    {
        #if UNITY_UV_STARTS_AT_TOP
            flipY = true;
        #else
            flipY = false;
        #endif
        float2 corr = fragPx - GPZ_ClipToPixel(cC, flipY);
        if(abs(corr.y) > 0.5 * LIL_SCREENPARAMS.y)
        {
            flipY = !flipY;
            corr = fragPx - GPZ_ClipToPixel(cC, flipY);
        }
        return corr;
    }

    static float2 gpz_eyeOrigin = 0;
    static float2 gpz_invDepthSize = 0;
    static float4 gpz_eyeE = float4(0, 0, 0, 1);
    void GPZ_SetupProjection()
    {
        gpz_eyeE = lilIsPerspective() ? float4(0, 0, 0, 1)
                 : float4(0, 0, -1.0, LIL_MATRIX_P._m23) / LIL_MATRIX_P._m22;
    }

    float GPZ_LinearDepth(float raw, float2 lp)
    {
        if(lilIsPerspective()) return LIL_TO_LINEARDEPTH(raw, lp);
        #if UNITY_REVERSED_Z
            float z = raw;
        #else
            float z = raw * 2.0 - 1.0;
        #endif
        return z * gpz_eyeE.z + gpz_eyeE.w;
    }

    float GPZ_EyeDepth(lilFragData fd)
    {
        return lilIsPerspective() ? fd.positionCS.w : dot(mul(LIL_MATRIX_VP, float4(fd.positionWS, 1)), gpz_eyeE);
    }

    bool GPZ_SetupDepth(float2 fragPx)
    {
        #if defined(SHADER_API_MOBILE)
            // Quest 3 standalone runs Low URP without DepthTexture; skip unbound _CameraDepthTexture.GetDimensions on Adreno Vulkan.
            gpz_invDepthSize = 0.0;
            return false;
        #else
        GPZ_SetupProjection();
        gpz_eyeOrigin = float2(floor(fragPx.x / LIL_SCREENPARAMS.x) * LIL_SCREENPARAMS.x, 0);
        #if defined(SHADER_API_D3D9) || defined(SHADER_TARGET_SURFACE_ANALYSIS)
            gpz_invDepthSize = 1.0 / LIL_SCREENPARAMS.xy;
            return LIL_ENABLED_DEPTH_TEX;
        #else
            float2 dim;
            #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED)
                float slices; _CameraDepthTexture.GetDimensions(dim.x, dim.y, slices);
            #else
                _CameraDepthTexture.GetDimensions(dim.x, dim.y);
            #endif
            gpz_invDepthSize = 1.0 / dim;
            return dim.x > 16;
        #endif
        #endif
    }

    void GPZ_DepthUVTransform(bool flipY, float2 corr, out float2 S, out float2 O)
    {
        float2 p0 = GPZ_ClipToPixel(float4(0, 0, 0, 1), flipY) + corr;
        float2 p1 = GPZ_ClipToPixel(float4(1, 1, 0, 1), flipY) + corr;
        O = lilCameraDepthTexel(p0) * gpz_invDepthSize;
        S = lilCameraDepthTexel(p1) * gpz_invDepthSize - O;
    }

    float GPZ_ReadDepthUV(float2 uv)
    {
    #if defined(SHADER_API_MOBILE)
        return 1e6;
    #else
        float raw = LIL_SAMPLE_SCREEN_LOD(_CameraDepthTexture, gpz_sampler_point_clamp, uv, 0).r;
        return GPZ_LinearDepth(raw, uv * LIL_SCREENPARAMS.xy);
    #endif
    }

    float GPZ_Smooth01(float x)
    {
        x = saturate(x);
        return x * x * (3.0 - 2.0 * x);
    }

    float GPZ_ReadDepth(float2 px)
    {
    #if defined(SHADER_API_MOBILE)
        return 1e6;
    #else
        float2 lp = px - gpz_eyeOrigin;
        if(any(lp < 0) || any(lp >= LIL_SCREENPARAMS.xy)) return 1e6;
        float2 uv = lilCameraDepthTexel(px) * gpz_invDepthSize;
        float raw = LIL_SAMPLE_SCREEN_LOD(_CameraDepthTexture, gpz_sampler_point_clamp, uv, 0).r;
        #if UNITY_REVERSED_Z
            if(raw <= 1e-6) return 1e6;
        #else
            if(raw >= 1.0 - 1e-6) return 1e6;
        #endif
        return GPZ_LinearDepth(raw, lp);
    #endif
    }

    float GPZ_IGN(float2 px)
    {
        return frac(52.9829189 * frac(dot(px, float2(0.06711056, 0.00583715))));
    }

    float2 GPZ_QuadPos(float2 px)
    {
        return step(0.5, frac(px * 0.5));
    }

    float2 GPZ_QuadShare(float2 v, float k, float2 px)
    {
    #if defined(SHADER_API_MOBILE)
        return v;
    #else
        float2 q  = GPZ_QuadPos(px);
        float3 vk = float3(v * k, k);
        float3 r0 = -ddy(vk * (1.0 - q.y));
        float3 r1 =  ddy(vk * q.y);
        float3 p00 = -ddx(r0 * (1.0 - q.x));
        float3 p10 =  ddx(r0 * q.x);
        float3 p01 = -ddx(r1 * (1.0 - q.x));
        float3 p11 =  ddx(r1 * q.x);
        float3 sum = vk * 2.0;
        sum += p00.z > 0 ? p00 : 0;
        sum += p10.z > 0 ? p10 : 0;
        sum += p01.z > 0 ? p01 : 0;
        sum += p11.z > 0 ? p11 : 0;
        return sum.z > 1e-4 ? sum.xy / sum.z : v;
    #endif
    }

    float GPZ_SlopeBias(lilFragData fd, float4 cC)
    {
        if(_GPZ_OccSlopeBias < 0.5) return 0;
        float  pxW = cC.w * 2.0 / max(LIL_SCREENPARAMS.y * abs(LIL_MATRIX_P._m11), 1e-4);
        float3 V   = lilIsPerspective() ? normalize(_WorldSpaceCameraPos.xyz - fd.positionWS) : LIL_MATRIX_V._m20_m21_m22;
        float  nv  = max(abs(dot(fd.N, V)), 0.1);
        return pxW * sqrt(saturate(1.0 - nv * nv)) / nv;
    }

    float GPZ_SSAO(lilFragData fd, float objScale, float rot, float u, float4 cC, float2 corr, bool flipY, float slope)
    {
    #if defined(SHADER_API_MOBILE)
        return 1.0;
    #else
        bool   dual = _GPZ_AOMode > 0.5;
        float  wideK = max(_GPZ_AOWide, 1.0);
        int    n    = (int)clamp(_GPZ_AOSamples, 1, 48);
        n = min(n, max(2, (int)ceil(n * gpz_fade)));
        float  invN = 1.0 / n;
        float  R    = _GPZ_AORadius * objScale;
        float3 N    = fd.N;
        float3 T    = GPZ_AnyTangent(N);
        float3 B    = cross(N, T);
        float4 cT   = mul(LIL_MATRIX_VP, float4(T * R, 0));
        float4 cB   = mul(LIL_MATRIX_VP, float4(B * R, 0));
        float4 cN   = mul(LIL_MATRIX_VP, float4(N * (R * _GPZ_AOCone), 0));
        float  bias = _GPZ_AOBias * objScale + slope;
        float  r0   = R + _GPZ_AORange.x * objScale;
        float  r1   = R + max(_GPZ_AORange.y, _GPZ_AORange.x + 1e-4) * objScale;

        float2 dir, rotStep;
        sincos(rot * 6.2831853, dir.y, dir.x);
        sincos(2.39996323, rotStep.y, rotStep.x);

        float  soft  = saturate(_GPZ_AOSoft);
        float  ramp  = R * (1.0 + 2.0 * soft);
        float  inRamp = 1.0 / ramp;
        float  rejS   = 1.0 / (r1 - r0);
        float  rejO   = -r0 * rejS;
        float2 uvS, uvO;
        GPZ_DepthUVTransform(flipY, corr, uvS, uvO);
        float ao = 0, wsum = 0;
        float last = (float)n - u;
        [loop] for(int i = 0; i < n; i++)
        {
            float  rest = (last - (float)i) * invN;
            float  lift = rest * rest;
            float  rad = sqrt(1.0 - rest);
            float  k   = dual && (i & 1) ? wideK : 1.0;
            float4 cs  = cC + (cT * dir.x + cB * dir.y) * (rad * k) + cN * lift;
            float  d   = GPZ_ReadDepthUV(cs.xy * rcp(cs.w) * uvS + uvO);
            float  diff = dot(cs, gpz_eyeE) - d - bias;
            float  w   = 1.0 - soft * 0.75 * rad * rad;
            ao   += w * GPZ_Smooth01(diff * inRamp / k) * (1.0 - GPZ_Smooth01(diff * rejS + rejO));
            wsum += w;
            dir = float2(dir.x * rotStep.x - dir.y * rotStep.y, dir.x * rotStep.y + dir.y * rotStep.x);
        }
        return pow(saturate(1.0 - ao / max(wsum, 1e-4)), _GPZ_AOPower);
    #endif
    }

    float GPZ_ContactShadow(lilFragData fd, float3 L, float objScale, float noise, float4 cC, float2 corr, bool flipY, float slope)
    {
    #if defined(SHADER_API_MOBILE)
        return 1.0;
    #else
        int    n    = (int)clamp(_GPZ_CSSteps, 1, 32);
        n = min(n, max(2, (int)ceil(n * gpz_fade)));
        float  invN = 1.0 / n;
        float  soft = saturate(_GPZ_CSSoft);
        float3 Ls   = L;
        if(soft > 0)
        {
            float3 T = GPZ_AnyTangent(L);
            float3 B = cross(L, T);
            float2 sc; sincos(frac(noise * 7.31 + 0.37) * 6.2831853, sc.y, sc.x);
            Ls = normalize(L + (T * sc.x + B * sc.y) * (soft * 0.35 * sqrt(frac(noise * 3.17 + 0.61))));
        }
        float4 cL   = mul(LIL_MATRIX_VP, float4(Ls * (_GPZ_CSLength * objScale), 0));
        float  bias = _GPZ_CSBias * objScale + slope;
        float  th   = _GPZ_CSThickness * objScale;
        float  rej  = _GPZ_CSReject * objScale;
        float  ramp = soft * 0.01 * objScale;
        float  inRamp = 1.0 / max(ramp, 1e-5);
        float  tipS = 1.0 / max(_GPZ_CSTipFade, 1e-3);
        float2 uvS, uvO;
        GPZ_DepthUVTransform(flipY, corr, uvS, uvO);

        float occ = 0;
        [loop] for(int i = 0; i < n; i++)
        {
            float  t  = ((float)i + noise) * invN;
            float4 cs = cC + cL * t;
            float  d  = GPZ_ReadDepthUV(cs.xy * rcp(cs.w) * uvS + uvO);
            float  diff = dot(cs, gpz_eyeE) - d - bias;
            if(diff > th && diff < rej)
            {
                float hit = GPZ_Smooth01(tipS - t * tipS);
                if(soft <= 0) { occ = hit; break; }
                hit *= saturate((diff - th) * inRamp);
                hit *= 1.0 - soft * 0.7 * t;
                occ = max(occ, hit);
            }
        }
        return 1.0 - occ * (1.0 - _GPZ_CSNormalBias + _GPZ_CSNormalBias * saturate(dot(fd.N, L)));
    #endif
    }

    float GPZ_SegSegDist(float3 p1, float3 q1, float3 p2, float3 q2, out float s, out float t)
    {
        float3 d1 = q1 - p1;
        float3 d2 = q2 - p2;
        float3 r  = p1 - p2;
        float  a  = dot(d1, d1);
        float  e  = dot(d2, d2);
        float  f  = dot(d2, r);
        s = 0; t = 0;
        if(a <= 1e-8 && e <= 1e-8) return length(r);
        if(a <= 1e-8) t = saturate(f / e);
        else
        {
            float c = dot(d1, r);
            if(e <= 1e-8) s = saturate(-c / a);
            else
            {
                float b = dot(d1, d2);
                float denom = a * e - b * b;
                s = denom > 1e-10 ? saturate((b * f - c * e) / denom) : 0;
                t = (b * s + f) / e;
                if(t < 0)      { t = 0; s = saturate(-c / a); }
                else if(t > 1) { t = 1; s = saturate((b - c) / a); }
            }
        }
        return length((p1 + d1 * s) - (p2 + d2 * t));
    }

    float GPZ_RodShadow(lilFragData fd, float3 p, float3 Lws)
    {
        if(_GPZ_RodEnable < 0.5) return 1;
        float3 n = 0, L = 0, a = 0, b = 0;
        float  R = 0.01, R1 = 0.02, bias = 0, reach = 0;
        #if defined(GPZ_USE_REAL)
        if(_GPZ_RealMode > 0.5)
        {
            GPZRealRod rod;
            if(!GPZ_RealRod(rod)) return 1;
            float u = GPZ_RealUnit();
            p     = fd.positionWS;
            n     = fd.N;
            L     = Lws;
            a     = rod.a;
            b     = rod.b;
            R     = rod.R;
            R1    = R + _GPZ_RodSoft * u;
            bias  = _GPZ_CSBias * u;
            reach = _GPZ_RodReach * u;
        }
        else
        #endif
        {
            if(_GPZ_DentOn < 0.5 || _GPZ_TipN < 0) return 1;
            p /= GPZ_AvatarScale();
            n     = normalize(mul((float3x3)LIL_MATRIX_I_M, fd.N));
            L     = normalize(mul((float3x3)LIL_MATRIX_I_M, Lws));
            a     = _GPZ_Origin.xyz + _GPZ_Axis.xyz * (_GPZ_Reach * _GPZ_TipN);
            b     = a - _GPZ_Axis.xyz * _GPZ_RodLength;
            R     = _GPZ_RodRadius;
            R1    = R + _GPZ_RodSoft;
            bias  = _GPZ_CSBias;
            reach = _GPZ_RodReach;
        }

        float s, t;
        float dP = GPZ_SegSegDist(p, p, a, b, s, t);
        float contact = 1.0 - smoothstep(R, R1, dP);

        float3 q  = p + n * bias;
        float  dC = GPZ_SegSegDist(q, q + L * reach, a, b, s, t);
        float  cast = (1.0 - smoothstep(R, R1, dC)) * (1.0 - smoothstep(0.6, 1.0, s));
        cast *= 1.0 - _GPZ_CSNormalBias + _GPZ_CSNormalBias * saturate(dot(fd.N, Lws));

        return (1.0 - cast * _GPZ_RodIntensity) * (1.0 - contact * _GPZ_RodAO);
    }

    float GPZ_AxisDistance(float3 p)
    {
        p /= GPZ_AvatarScale();
        bool   custom = _GPZ_OccAxisA.w > 0.5;
        float3 a  = custom ? _GPZ_OccAxisA.xyz : _GPZ_Origin.xyz;
        float3 ab = custom ? _GPZ_OccAxisB.xyz - _GPZ_OccAxisA.xyz : float3(0, 0, -_GPZ_Reach);
        float  t  = saturate(dot(p - a, ab) / max(dot(ab, ab), 1e-8));
        return length(p - (a + ab * t));
    }

    void GPZ_ComputeOcclusion(inout lilFragData fd)
    {
        gpz_vis = 1.0; gpz_toon = 0.0; gpz_ao = 1.0; gpz_cs = 1.0; gpz_rod = 1.0; gpz_depthState = 0;
        bool run = _GPZ_OccEnable > 0.5;
        #if LIL_RENDER == 2
            run = run && fd.col.a >= _SubpassCutoff;
        #endif
        bool generic = _GPZ_OccMode > 0.5;
        float objScale = max(GPZ_ObjScale() * (generic ? _GPZ_UnitScale * max(_GPZ_AvatarScale, 1e-3) : GPZ_AvatarScale() * GPZ_SizeScale()), 1e-4);

        float weight = 0;
        float fade = 1.0;
        float computed = 0;
        if(run)
        {
            #if defined(GPZ_NO_MASK)
                weight = 1.0;
            #else
                weight = LIL_SAMPLE_2D(_GPZ_ShadowMask, lil_sampler_linear_repeat, fd.uvMain).g;
            #endif
            float3 pOS = 0;
            if(!generic)
            {
                pOS = mul(LIL_MATRIX_I_M, float4(fd.positionWS, 1)).xyz;
                if(_GPZ_OccRange > 0) weight *= 1.0 - smoothstep(_GPZ_OccRange * 0.8, _GPZ_OccRange, GPZ_AxisDistance(pOS) / GPZ_SizeScale());
            }
            if(weight > 0.001)
            {
                float3 L = _GPZ_CSLightMode < 0.5 ? fd.L : normalize(mul((float3x3)LIL_MATRIX_M, _GPZ_CSDir.xyz));
                if(!generic) gpz_rod = GPZ_RodShadow(fd, pOS, L);

                if(!GPZ_SetupDepth(fd.positionCS.xy)) gpz_depthState = -1;
                else
                {
                    float dist = GPZ_EyeDepth(fd) / objScale;
                    fade = 1.0 - smoothstep(_GPZ_OccFade.x, max(_GPZ_OccFade.y, _GPZ_OccFade.x + 1e-3), dist);
                    fade = max(fade, _GPZ_EditorNoFade);
                    if(_GPZ_AOSamples > 16.5 || _GPZ_CSSteps > 16.5) fade = 1.0;
                    gpz_fade = fade;
                    if(weight * fade > 0.001)
                    {
                        gpz_depthState = 1;
                        computed = 1;
                        float4 cC = mul(LIL_MATRIX_VP, float4(fd.positionWS, 1));
                        bool flipY;
                        float2 corr = GPZ_CenterCorrection(cC, fd.positionCS.xy, flipY);
                        float rot, u, csNoise;
                        if(_GPZ_OccSmooth > 0.5)
                        {
                            float2 q = GPZ_QuadPos(fd.positionCS.xy);
                            float  qn = GPZ_IGN(floor(fd.positionCS.xy * 0.5) + float2(GPZ_EYE_INDEX * 5.0, 0.0));
                            rot     = frac(qn * _GPZ_AOJitter + (q.x + 2.0 * q.y) * 0.25);
                            u       = (q.y + 2.0 * q.x + 0.5) * 0.25;
                            csNoise = frac(qn + u);
                        }
                        else
                        {
                            float noise = GPZ_IGN(fd.positionCS.xy + float2(GPZ_EYE_INDEX * 5.0, 0.0));
                            rot = noise * _GPZ_AOJitter; u = 0.5; csNoise = noise;
                        }
                        float slope = GPZ_SlopeBias(fd, cC);
                        if(_GPZ_AOEnable > 0.5 && _GPZ_AOIntensity > 0)
                            gpz_ao = GPZ_SSAO(fd, objScale, rot, u, cC, corr, flipY, slope);
                        gpz_cs = _GPZ_CSEnable > 0.5 && _GPZ_CSIntensity > 0.001 ? GPZ_ContactShadow(fd, L, objScale, csNoise, cC, corr, flipY, slope) : 1.0;
                    }
                }
            }
        }

        float2 quadAvg = GPZ_QuadShare(float2(gpz_ao, gpz_cs), computed, fd.positionCS.xy);
        if(_GPZ_OccSmooth > 0.5 && computed > 0.5) { gpz_ao = quadAvg.x; gpz_cs = quadAvg.y; }

        float depthVis = 1.0;
        if(computed > 0.5) depthVis = lerp(1.0, saturate(lerp(1.0, gpz_ao, _GPZ_AOIntensity)) * saturate(lerp(1.0, gpz_cs, _GPZ_CSIntensity)), fade);
        gpz_vis = lerp(1.0, gpz_rod * depthVis, weight);
        float toonVis = 1.0;
        if(computed > 0.5) toonVis = lerp(1.0, saturate(lerp(1.0, gpz_ao, _GPZ_AOIntensity * GPZ_TOON_AO_GAIN)) * saturate(lerp(1.0, gpz_cs, _GPZ_CSIntensity)), fade);
        gpz_toon = (1.0 - lerp(1.0, gpz_rod * toonVis, weight)) / GPZ_TOON_REACH;
    }

    bool GPZ_ToonAvailable()
    {
        #if defined(LIL_FEATURE_SHADOW)
            return _UseShadow;
        #else
            return false;
        #endif
    }

    void GPZ_BendNormal(inout lilFragData fd)
    {
        if(gpz_vis >= 0.999 || abs(_GPZ_OccApply - 1) < 0.5 || _GPZ_OccApply > 2.5) return;
        float3 N1 = fd.N;
        #if defined(LIL_FEATURE_NORMAL_1ST) || defined(LIL_FEATURE_NORMAL_2ND)
            N1 = lerp(fd.origN, fd.N, _ShadowNormalStrength);
        #endif
        float d  = dot(fd.L, N1);
        float ln = saturate(d * 0.5 + 0.5);
        float lnT = ln * gpz_vis;
        #if defined(LIL_FEATURE_SHADOW)
            // トゥーン: 影の量を、このマテリアルの 1 影の境界までの距離で測る（境界の設定が違っても同じ所に出る）。
            if(_GPZ_OccApply < 0.5)
            {
                float bMin = saturate(_ShadowBorder - _ShadowBlur * 0.5);
                float over = saturate((gpz_toon - 1.0) / (1.0 / GPZ_TOON_REACH - 1.0));
                lnT = gpz_toon <= 1.0 ? ln - gpz_toon * max(ln - bMin, 0.0) : min(ln, bMin) * (1.0 - over);
            }
        #endif
        float dT = 2.0 * lnT - 1.0;
        float3 delta = fd.L * (dT - d);
        fd.N += delta;
        fd.origN += delta;
    }

    void GPZ_ApplyColor(inout lilFragData fd)
    {
        if(gpz_vis >= 0.999) return;
        if(_GPZ_OccApply > 2.5)
        {
            float  lumA  = dot(fd.albedo, float3(0.299, 0.587, 0.114));
            float3 trace = saturate(lerp(lumA.xxx, fd.albedo, _GPZ_OccTraceSat)) * _GPZ_OccTraceValue;
            float  light = dot(fd.col.rgb, float3(0.299, 0.587, 0.114)) / max(lumA, 1e-4);
            fd.col.rgb = lerp(fd.col.rgb, trace * light, 1.0 - gpz_vis);
            return;
        }
        bool color = abs(_GPZ_OccApply - 1) < 0.5 || _GPZ_OccApply > 1.5 || !GPZ_ToonAvailable();
        if(color) fd.col.rgb *= lerp(1.0, _GPZ_OccColor.rgb, 1.0 - gpz_vis);
    }

    void GPZ_Debug(inout lilFragData fd, float press)
    {
    #if defined(SHADER_API_MOBILE)
        return;
    #else
        if(_GPZ_OccDebug < 0.5) return;
        bool hasDepth = GPZ_SetupDepth(fd.positionCS.xy);
        float3 none = gpz_depthState < 0 ? float3(1, 0, 1) : float3(0.15, 0.15, 0.3);
        if(abs(_GPZ_OccDebug - 1) < 0.5)      fd.col.rgb = gpz_depthState > 0 ? gpz_ao.xxx : none;
        else if(abs(_GPZ_OccDebug - 2) < 0.5) fd.col.rgb = gpz_depthState > 0 ? gpz_cs.xxx : none;
        else if(abs(_GPZ_OccDebug - 3) < 0.5) fd.col.rgb = lerp(float3(0.2, 0.2, 0.25), float3(1, 0.1, 0.1), saturate(press));
        else if(abs(_GPZ_OccDebug - 5) < 0.5) fd.col.rgb = gpz_rod.xxx;
        else if(abs(_GPZ_OccDebug - 4) < 0.5)
        {
            if(!hasDepth) { fd.col.rgb = float3(1, 0, 1); return; }
            float d = GPZ_ReadDepth(fd.positionCS.xy);
            fd.col.rgb = d > 1e5 ? float3(0, 0, 0.5) : frac(d * 4.0).xxx * 0.8 + 0.2 * saturate(1 - d / 5.0);
        }
        else if(abs(_GPZ_OccDebug - 6) < 0.5)
        {
            if(!hasDepth) { fd.col.rgb = float3(1, 0, 1); return; }
            float d = GPZ_ReadDepth(fd.positionCS.xy);
            bool flipY;
            float2 corr = GPZ_CenterCorrection(mul(LIL_MATRIX_VP, float4(fd.positionWS, 1)), fd.positionCS.xy, flipY);
            float3 c = d > 1e5 ? float3(0.1, 0.2, 1)
                     : abs(d - GPZ_EyeDepth(fd)) > 0.03 ? float3(1, 0.1, 0.1)
                     : length(corr) > 2.0 ? float3(1, 0.9, 0.1) : float3(0.1, 1, 0.2);
            float stripe = GPZ_EYE_INDEX > 0.5 && frac((fd.positionCS.x + fd.positionCS.y) / 16.0) < 0.5 ? 0.35 : 1.0;
            fd.col.rgb = c * stripe;
        }
        else if(abs(_GPZ_OccDebug - 7) < 0.5)
        {
            if(!hasDepth) { fd.col.rgb = float3(1, 0, 1); return; }
            float3 dim = float3(LIL_SCREENPARAMS.xy, 2);
            #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED)
                _CameraDepthTexture.GetDimensions(dim.x, dim.y, dim.z);
            #elif !defined(SHADER_API_D3D9) && !defined(SHADER_TARGET_SURFACE_ANALYSIS)
                _CameraDepthTexture.GetDimensions(dim.x, dim.y);
            #endif
            float2 rs = dim.xy / LIL_SCREENPARAMS.xy;
            float3 tint = dim.z < 1.5 ? float3(0.7, 0.3, 1)
                        : all(abs(rs - 1) < 0.01) ? float3(1, 1, 1)
                        : abs(rs.x - 2) < 0.02 && abs(rs.y - 1) < 0.01 ? float3(1, 0.9, 0.1)
                        : abs(rs.x - 0.5) < 0.01 && abs(rs.y - 1) < 0.01 ? float3(1, 0.5, 0.1)
                        : float3(1, 0.15, 0.15);
            float2 px = fd.positionCS.xy;
            if(any(px - gpz_eyeOrigin >= LIL_SCREENPARAMS.xy)) { fd.col.rgb = float3(0, 1, 1); return; }
            float d = GPZ_ReadDepth(px);
            fd.col.rgb = d > 1e5 ? float3(0, 0, 0.5) : (frac(d * 4.0).xxx * 0.8 + 0.2) * tint;
        }
    #endif
    }
#else
    #define GPZ_ComputeOcclusion(fd)
    #define GPZ_BendNormal(fd)
    #define GPZ_ApplyColor(fd)
    #define GPZ_Debug(fd, press)
#endif

#if defined(GPZ_USE_LIGHT)
    static float gpz_light = 0;

    float GPZ_LightOne(float3 p, float3 n, float4 pos, float4 dir, float4 prm)
    {
        if(prm.x <= 0) return 0;
        float3 v  = p - pos.xyz;
        float  d  = length(v);
        float3 vd = v / max(d, 1e-5);
        float cone = smoothstep(dir.w, max(prm.y, dir.w + 1e-4), dot(vd, dir.xyz));
        float dist = 1.0 - smoothstep(pos.w * prm.z, pos.w, d);
        float face = smoothstep(-0.25, 0.35, dot(n, -vd));
        return prm.x * cone * dist * face;
    }

    void GPZ_ComputeLight(lilFragData fd)
    {
        gpz_light = 0;
        if(_GPZ_LightEnable < 0.5) return;
        float  u = max(_GPZ_LightUnit * max(_GPZ_AvatarScale, 1e-3), 1e-4);
        float3 p = mul(LIL_MATRIX_I_M, float4(fd.positionWS, 1)).xyz / u;
        float3 n = normalize(mul(fd.N, (float3x3)LIL_MATRIX_M));
        float a0 = GPZ_LightOne(p, n, _GPZ_LightPos0, _GPZ_LightDir0, _GPZ_LightPrm0);
        float a1 = GPZ_LightOne(p, n, _GPZ_LightPos1, _GPZ_LightDir1, _GPZ_LightPrm1);
        float a2 = GPZ_LightOne(p, n, _GPZ_LightPos2, _GPZ_LightDir2, _GPZ_LightPrm2);
        gpz_light = 1.0 - (1.0 - saturate(a0)) * (1.0 - saturate(a1)) * (1.0 - saturate(a2));
    }

    void GPZ_LightBend(inout lilFragData fd)
    {
        if(gpz_light <= 0.001) return;
        float k = gpz_light * _GPZ_LightToon;
        if(k > 0)
        {
            float3 N1 = fd.N;
            #if defined(LIL_FEATURE_NORMAL_1ST) || defined(LIL_FEATURE_NORMAL_2ND)
                N1 = lerp(fd.origN, fd.N, _ShadowNormalStrength);
            #endif
            float d  = dot(fd.L, N1);
            float ln = saturate(d * 0.5 + 0.5);
            float dT = 2.0 * lerp(ln, 1.0, k) - 1.0;
            float3 delta = fd.L * (dT - d);
            fd.N += delta;
            fd.origN += delta;
        }
        fd.attenuation = lerp(fd.attenuation, 1.0, saturate(gpz_light * _GPZ_LightCast));
    }

    void GPZ_LightDebug(inout lilFragData fd)
    {
        if(_GPZ_LightDebug < 0.5) return;
        fd.col.rgb = lerp(float3(0.12, 0.12, 0.2), float3(1.0, 0.9, 0.3), gpz_light);
    }
#else
    #define GPZ_ComputeLight(fd)
    #define GPZ_LightBend(fd)
    #define GPZ_LightDebug(fd)
#endif

#if defined(GPZ_USE_REAL)
    float GPZ_StickHash(float3 p)
    {
        p = frac(p * float3(0.1031, 0.1030, 0.0973));
        p += dot(p, p.yxz + 33.33);
        return frac((p.x + p.y) * p.z);
    }

    float GPZ_StickNoise(float3 p)
    {
        float3 i = floor(p);
        float3 f = frac(p);
        f = f * f * (3.0 - 2.0 * f);
        float a = lerp(lerp(GPZ_StickHash(i), GPZ_StickHash(i + float3(1, 0, 0)), f.x),
                       lerp(GPZ_StickHash(i + float3(0, 1, 0)), GPZ_StickHash(i + float3(1, 1, 0)), f.x), f.y);
        float b = lerp(lerp(GPZ_StickHash(i + float3(0, 0, 1)), GPZ_StickHash(i + float3(1, 0, 1)), f.x),
                       lerp(GPZ_StickHash(i + float3(0, 1, 1)), GPZ_StickHash(i + float3(1, 1, 1)), f.x), f.y);
        return lerp(a, b, f.z);
    }

    float GPZ_StickSmax(float a, float b, float k)
    {
        float h = max(k - abs(a - b), 0.0) / k;
        return max(a, b) + h * h * k * 0.25;
    }

    static float gpz_stickA = 0;
    static float gpz_stickDrip = 0;

    float GPZ_StickField(float3 x, float3 d, float3 g, float3 n, float R, float Lr)
    {
        float A  = saturate(gpz_stickA);
        float S  = max(_GPZ_RealStickSize, 0.01);
        float3 q = x / S;
        float Rq = R / S;
        float Lq = Lr / S;
        float lq = length(q);
        float3 dir = q / max(lq, 1e-5);
        float ax  = dot(q, d);

        float3 np[5];
        float  nv[5];
        np[0] = dir * 2.1 + 11.3;
        np[1] = dir * 3.3 + 3.7;
        np[2] = dir * 1.7 + 23.1;
        np[3] = q * 24.0 + 5.1;
        np[4] = q * 42.0 + 17.0;
        [loop] for(int ni = 0; ni < 5; ni++) nv[ni] = GPZ_StickNoise(np[ni]);

        float r0 = Rq + 0.010 + 0.016 * A;
        float rc = r0 * 0.52;
        float f  = rc * (0.8 + 0.5 * nv[0]) - lq;

        float fin = nv[1];
        float fr  = r0 * 1.25 * (0.4 + 0.6 * A) * (0.55 + 0.45 * nv[2]);
        float ft  = saturate((lq - rc * 0.7) / fr);
        float ff  = min((fin - 0.36 - 0.5 * ft * ft * ft) * lq * 0.42, rc * 0.7 + fr - lq);
        f = GPZ_StickSmax(f, ff, 0.004);

        float back  = min(0.12, Lq * 0.7);
        float reach = 0.05 + 0.07 * A;
        float3 qs   = q - d * clamp(ax, -back, reach);
        float ds    = length(qs);
        float Rm    = Rq + 0.022 + 0.026 * A;
        float dens  = saturate(1.0 - ds / Rm) * (1.0 - 0.6 * saturate(-ax / max(back, 1e-4)));
        float face  = smoothstep(-0.25, 0.2, -dot(n, qs / max(ds, 1e-5)));
        float spl   = nv[3];
        float fs = (dens * 1.5 * face + spl - 1.38) * 0.03;
        f = GPZ_StickSmax(f, fs < 0.0 ? fs * 8.0 : fs, 0.003);

        float3 sd = cross(g, n);
        float  sl = length(sd);
        sd = sl > 1e-3 ? sd / sl : GPZ_AnyTangent(g);
        float s   = dot(q, g);
        float a   = dot(q, sd);
        float w   = 0.015;
        float k   = floor(a / w);
        float h1  = GPZ_StickHash(float3(k, 3.7, 1.3));
        float h2  = GPZ_StickHash(float3(k, 9.1, 5.9));
        float h3  = GPZ_StickHash(float3(k, 2.3, 8.4));
        float ac  = (k + 0.3 + 0.4 * h3) * w;
        float len = (0.018 + 0.075 * h2) * (0.25 + 0.75 * saturate(gpz_stickDrip)) * A * step(0.4, h1) * step(abs(ac), r0 * 0.7);
        float sc  = clamp(s, 0.0, len);
        float hw  = (0.0030 + 0.0018 * h3) * lerp(1.0, 0.65, saturate(sc / max(len, 1e-4)));
        float bulb = smoothstep(len - 0.012, len - 0.002, s) * 0.0030;
        float fdr = hw + bulb - length(float2(a - ac, s - sc));
        fdr = min(fdr, r0 * 1.2 - length(q - g * s));
        f = len > 0.0 ? GPZ_StickSmax(f, fdr, 0.003) : f;
        f += (nv[4] - 0.5) * 0.0022 * saturate(f / 0.002);
        return f * S;
    }

    float3 GPZ_QInvRot(float4 q, float3 v)
    {
        float3 u = -q.xyz;
        return v + 2.0 * cross(u, cross(u, v) + q.w * v);
    }

    void GPZ_RealSlot(int id, out float4x4 F0, out float4x4 F8, out float4 FD8, out float4x4 W8)
    {
        F0  = _VRChatContact_Transforms_GPZ_RealL[0];
        F8  = _VRChatContact_Transforms_GPZ_RealL[8];
        FD8 = _VRChatContact_Data_GPZ_RealL[8];
        W8  = _VRChatContact_Transforms_GPZ_Real[8];
        #define GPZ_SLOT(N, X, Y) if(id == N) { F0 = _VRChatContact_Transforms_GPZ_Real##X[0]; F8 = _VRChatContact_Transforms_GPZ_Real##X[8]; FD8 = _VRChatContact_Data_GPZ_Real##X[8]; W8 = _VRChatContact_Transforms_GPZ_Real##Y[8]; }
        GPZ_SLOT(1, LBL, BL)
        GPZ_SLOT(2, LBR, BR)
        GPZ_SLOT(3, LT,  T)
        GPZ_SLOT(4, LTL, TL)
        GPZ_SLOT(5, LTR, TR)
        GPZ_SLOT(6, LH,  H)
        GPZ_SLOT(7, LHL, HL)
        GPZ_SLOT(8, LHR, HR)
        #undef GPZ_SLOT
    }

    bool GPZ_RealStickOn()
    {
        return _GPZ_RealStick > 0.0 && _GPZ_RealEnable > 0.5 && _GPZ_RealMode > 0.5;
    }

    bool GPZ_CumSkinOn()
    {
        return _GPZ_CumSkinDir.w > 0.0 && _GPZ_CumSkin * _GPZ_CumSkinSite > 0.0 && _GPZ_RealMode < 0.5;
    }

    float GPZ_StickHeightAt(float3 pR, float3 nR, float3 pW, float3 nW, bool useRest, bool useReal, bool cum)
    {
        float u  = GPZ_RealUnit();
        float s  = GPZ_AvatarScale();
        float sw = 0.01 * u;
        float f  = -1.0;
        [loop] for(int part = 0; part < 4; part++)
        {
            bool isCum = part == 3;
            if(isCum ? !cum : !useReal) continue;

            float3 gq  = 0.0;
            float3 gn  = 0.0;
            float  sx  = 0.0;
            float  on  = 1.0;
            bool   okL = true;
            bool   okR = true;
            if(!isCum)
            {
                on = part == 0 ? _GPZ_RealPartB : part == 1 ? _GPZ_RealPartT : _GPZ_RealPartH;
                if(useRest)
                {
                    float4 pos = part == 0 ? _GPZ_RealRestPosB : part == 1 ? _GPZ_RealRestPosT : _GPZ_RealRestPosH;
                    float4 rot = part == 0 ? _GPZ_RealRestRotB : part == 1 ? _GPZ_RealRestRotT : _GPZ_RealRestRotH;
                    gq = GPZ_QInvRot(rot, pR - pos.xyz) * s;
                    gn = GPZ_QInvRot(rot, nR);
                    sx = gq.x;
                }
                else
                {
                    float4x4 M8 = _VRChatContact_Transforms_GPZ_Real[8];
                    if(part == 1) M8 = _VRChatContact_Transforms_GPZ_RealT[8];
                    if(part == 2) M8 = _VRChatContact_Transforms_GPZ_RealH[8];
                    sx = dot(pW - M8._m03_m13_m23, normalize(M8._m00_m10_m20));
                }
                if(useRest || part != 1)
                {
                    float4 dl = part == 0 ? _VRChatContact_Data_GPZ_RealLBL[8] : part == 1 ? _VRChatContact_Data_GPZ_RealLTL[8] : _VRChatContact_Data_GPZ_RealLHL[8];
                    float4 dr = part == 0 ? _VRChatContact_Data_GPZ_RealLBR[8] : part == 1 ? _VRChatContact_Data_GPZ_RealLTR[8] : _VRChatContact_Data_GPZ_RealLHR[8];
                    okL = asint(dl.y) > 0;
                    okR = asint(dr.y) > 0;
                }
            }

            bool  runL = okL && sx < sw;
            bool  runR = okR && sx > -sw;
            float vm = -1.0;
            float vl = -1.0;
            float vr = -1.0;
            [loop] for(int side = 0; side < 3; side++)
            {
                bool run = isCum ? side == 0 : side == 0 ? (!okL || !okR) : side == 1 ? runL : runR;
                if(!run) continue;

                float3 x  = 0.0;
                float3 d  = float3(0.0, 0.0, 1.0);
                float3 g  = float3(0.0, -1.0, 0.0);
                float3 n  = nR;
                float  R  = 1e-4;
                float  Lr = 0.0;
                if(isCum)
                {
                    gpz_stickA    = _GPZ_CumSkin * _GPZ_CumSkinSite;
                    gpz_stickDrip = _GPZ_CumSkinDrip;
                    x  = (pR - _GPZ_CumSkinTip.xyz) * s / u;
                    d  = normalize(_GPZ_CumSkinDir.xyz);
                    R  = max(_GPZ_CumSkinTip.w * s, 1e-4) / u;
                    Lr = _GPZ_CumSkinDir.w * s / u;
                }
                else
                {
                    float4x4 F0, F8, W8;
                    float4   FD8;
                    GPZ_RealSlot(part * 3 + side, F0, F8, FD8, W8);
                    GPZRealRod rod;
                    bool ok = GPZ_RealRodFrom(F0, asint(FD8.y), rod) && on > 0.5;
                    if(!ok) continue;
                    gpz_stickA    = _GPZ_RealStick;
                    gpz_stickDrip = _GPZ_RealStickDrip;
                    float3 fx = normalize(F8._m00_m10_m20);
                    float3 fy = normalize(F8._m01_m11_m21);
                    float3 fz = normalize(F8._m02_m12_m22);
                    float3 tF = rod.tip - F8._m03_m13_m23;
                    float3 c  = float3(dot(tF, fx), dot(tF, fy), dot(tF, fz));
                    float3 q  = gq;
                    n = gn;
                    if(!useRest)
                    {
                        float3 lx = normalize(W8._m00_m10_m20);
                        float3 ly = normalize(W8._m01_m11_m21);
                        float3 lz = normalize(W8._m02_m12_m22);
                        float3 pL = pW - W8._m03_m13_m23;
                        q = float3(dot(pL, lx), dot(pL, ly), dot(pL, lz));
                        n = float3(dot(nW, lx), dot(nW, ly), dot(nW, lz));
                    }
                    x  = (q - c) / u;
                    d  = float3(dot(rod.dir, fx), dot(rod.dir, fy), dot(rod.dir, fz));
                    g  = -float3(fx.y, fy.y, fz.y);
                    R  = rod.R / u;
                    Lr = length(rod.tip - rod.b) / u;
                }

                float v = GPZ_StickField(x, d, g, n, R, Lr);
                if(side == 0) vm = v; else if(side == 1) vl = v; else vr = v;
            }

            if(isCum) f = max(f, vm);
            else      f = max(f, lerp(runL ? vl : vm, runR ? vr : vm, smoothstep(-sw, sw, sx)));
        }
        return f;
    }

    float GPZ_SkinHeightRest(float3 pR, float3 nR)
    {
        return GPZ_StickHeightAt(pR, nR, pR, nR, true, GPZ_RealStickOn(), GPZ_CumSkinOn());
    }

    float GPZ_StickDome(float f)
    {
        float h = 1.0 - saturate(f / 0.011);
        return 1.0 - h * h;
    }

    float3 GPZ_OctDecode(float v)
    {
        float  iy = floor(v / 4096.0);
        float2 o  = float2(v - iy * 4096.0, iy) / 4095.0 * 2.0 - 1.0;
        float3 n  = float3(o, 1.0 - abs(o.x) - abs(o.y));
        float  t  = saturate(-n.z);
        n.xy += float2(n.x >= 0.0 ? -t : t, n.y >= 0.0 ? -t : t);
        return normalize(n);
    }

    void GPZ_RealSkin(inout float3 pOS, float3 nOS, float2 uv6, float2 uv7)
    {
    #if defined(SHADER_API_MOBILE)
        return;
    #else
        if(_GPZ_RealJet < 2.5) return;
    #if defined(GPZ_VERTEX_NORMAL)
        if(!GPZ_RealStickOn() && !GPZ_CumSkinOn()) { pOS = 0; return; }
        float  f  = GPZ_SkinHeightRest(float3(uv6, uv7.x), GPZ_OctDecode(uv7.y));
        float  h  = smoothstep(-0.004, 0.010, f);
        float3 pW = lilTransformOStoWS(pOS);
        float3 nW = normalize(mul((float3x3)LIL_MATRIX_M, nOS));
        pW += nW * ((0.0004 + _GPZ_RealStickThick * h) * GPZ_RealUnit());
        pW += (_WorldSpaceCameraPos - pW) * 0.0004;
        pOS = lilTransformWStoOS(pW);
    #else
        pOS = 0;
    #endif
    #endif
    }
#else
    #define GPZ_RealSkin(p, n, a, b)
#endif

#if defined(GPZ_VERTEX_NORMAL) && defined(GPZ_USE_REAL) && !defined(SHADER_API_MOBILE)
    static float gpz_stick = 0;

    void GPZ_RealStickApply(inout lilFragData fd, float3 rest)
    {
        float3 gwx = ddx(fd.positionWS);
        float3 gwy = ddy(fd.positionWS);
        float3 grx = ddx(rest);
        float3 gry = ddy(rest);
        bool skin = _GPZ_RealJet > 2.5;
        if(skin)
        {
            if(!GPZ_RealStickOn() && !GPZ_CumSkinOn()) discard;
        }
    #if defined(GPZ_FORWARD_BASE)
        else if(_GPZ_RealStick <= 0.0 || _GPZ_RealStickColor.a <= 0.0 || _GPZ_RealEnable < 0.5 || _GPZ_RealMode < 0.5 || _GPZ_RealJet > 0.5) return;
    #else
        else return;
    #endif
        float3 n0 = normalize(fd.origN);
        float  u   = GPZ_RealUnit();
        float  e   = 0.0006 * u;
        float3 tg  = GPZ_AnyTangent(n0);
        float3 bt  = cross(n0, tg);
        float  f = -1.0, ht = -1.0, hb = -1.0;
        bool   useRest = _GPZ_RealStickRest > 0.5 || skin;
        float3 nr = n0;
        float3 r1 = 0.0;
        float3 r2 = 0.0;
        if(useRest)
        {
            float A   = dot(gwx, gwx);
            float B   = dot(gwx, gwy);
            float C   = dot(gwy, gwy);
            float det = A * C - B * B;
            if(det < 1e-24) { if(skin) discard; return; }
            float2 ct = float2(dot(tg, gwx) * C - dot(tg, gwy) * B, dot(tg, gwy) * A - dot(tg, gwx) * B) / det;
            float2 cb = float2(dot(bt, gwx) * C - dot(bt, gwy) * B, dot(bt, gwy) * A - dot(bt, gwx) * B) / det;
            r1 = grx * ct.x + gry * ct.y;
            r2 = grx * cb.x + gry * cb.y;
            nr = cross(r1, r2);
            float  nl = length(nr);
            if(nl < 1e-8) { if(skin) discard; return; }
            nr /= nl;
            float3 ngw = cross(gwx, gwy);
            ngw /= max(length(ngw), 1e-12);
            float  nz  = dot(n0, ngw);
            float3 nt  = n0 - ngw * nz;
            float2 cn  = float2(dot(nt, gwx) * C - dot(nt, gwy) * B, dot(nt, gwy) * A - dot(nt, gwx) * B) / det;
            float  rs1 = length(r1);
            nr = normalize(nr * abs(nz) + (grx * cn.x + gry * cn.y) / max(rs1, 1e-6));
        }
        bool useReal = !skin || GPZ_RealStickOn();
        bool cum  = skin && GPZ_CumSkinOn();
        [loop] for(int gs = 0; gs < 3; gs++)
        {
            float3 oR = gs == 1 ? r1 * e : gs == 2 ? r2 * e : float3(0.0, 0.0, 0.0);
            float3 oW = gs == 1 ? tg * e : gs == 2 ? bt * e : float3(0.0, 0.0, 0.0);
            float  v  = GPZ_StickHeightAt(rest + oR, nr, fd.positionWS + oW, n0, useRest, useReal, cum);
            if(gs == 0) f = v; else if(gs == 1) ht = v; else hb = v;
        }
        if(skin)
        {
            if(f <= 0.0) discard;
            float  hs  = GPZ_StickDome(f);
            float3 ns  = normalize(n0 - (tg * (GPZ_StickDome(ht) - hs) + bt * (GPZ_StickDome(hb) - hs)) * (0.008 * u / e));
            fd.N = normalize(fd.N + (ns - n0));
            fd.ln = dot(fd.L, fd.N);
            fd.nv = saturate(dot(fd.N, fd.V));
            fd.nvabs = abs(dot(fd.N, fd.V));
            fd.uvRim = float2(fd.nvabs, fd.nvabs);
            fd.uvMat = mul(fd.cameraMatrix, fd.N).xy * 0.5 + 0.5;
            fd.reflectionN = fd.N;
            fd.matcapN = fd.N;
            fd.matcap2ndN = fd.N;
            fd.col.a *= smoothstep(0.0, 0.0012, f);
            return;
        }

        float  amb = smoothstep(-0.0035, 0.0, f);
        if(amb <= 0.0) return;
        float  wet = smoothstep(0.0, 0.0012, f);
        fd.col.rgb *= lerp(1.0, 0.84, amb * amb * (1.0 - wet));
        if(wet <= 0.0) return;

        float  h   = GPZ_StickDome(f);
        ht = GPZ_StickDome(ht);
        hb = GPZ_StickDome(hb);
        float  k   = 0.008 * u / e;
        float3 nn  = normalize(n0 - (tg * (ht - h) + bt * (hb - h)) * k);

        fd.N = normalize(fd.N + (nn - n0));
        fd.ln = dot(fd.L, fd.N);
        fd.nv = saturate(dot(fd.N, fd.V));
        fd.nvabs = abs(dot(fd.N, fd.V));
        fd.uvRim = float2(fd.nvabs, fd.nvabs);
        fd.uvMat = mul(fd.cameraMatrix, fd.N).xy * 0.5 + 0.5;
        fd.reflectionN = fd.N;
        fd.matcapN = fd.N;
        fd.matcap2ndN = fd.N;

        float  thick = smoothstep(0.0, 0.0022, f) * _GPZ_RealStickColor.a;
        float3 lit   = _GPZ_RealStickColor.rgb;
        float3 shd   = lit * lerp(float3(1.0, 1.0, 1.0), saturate(fd.col.rgb * 1.15), 0.55) * 0.9;
        float  up    = saturate(0.5 + 0.5 * dot(nn, normalize(fd.L + fd.V * 0.6)));
        float  body  = lerp(0.35, 1.0, up) * lerp(0.75, 1.0, h);
        fd.col.rgb = lerp(fd.col.rgb, lerp(shd, lit, body), thick);
        gpz_stick = wet * lerp(0.35, 1.0, h);
    }

  #if defined(GPZ_FORWARD_BASE)
    void GPZ_RealStickGloss(inout lilFragData fd)
    {
        if(gpz_stick <= 0.0) return;
        float3 H = normalize(fd.L + fd.V);
        float  nh = saturate(dot(fd.N, H));
        float  s = smoothstep(0.985, 0.996, nh) * 0.85 + pow(nh, 24.0) * 0.16 + pow(saturate(1.0 - fd.nvabs), 3.0) * 0.18;
        fd.col.rgb += fd.lightColor * (s * gpz_stick);
    }
  #else
    #define GPZ_RealStickGloss(fd)
  #endif
#else
    #define GPZ_RealStickApply(fd, r)
    #define GPZ_RealStickGloss(fd)
#endif

#if defined(GPZ_SHADE)
    void GPZ_SquishShadeApply(inout lilFragData fd, float shade)
    {
        if(_GPZ_SquishShadeColor.a <= 0 || shade <= 0) return;
        float s = saturate(shade);
        fd.col.rgb *= lerp(1.0, _GPZ_SquishShadeColor.rgb, _GPZ_SquishShadeColor.a * s * s);
    }
#else
    #define GPZ_SquishShadeApply(fd, shade)
#endif

#if defined(GPZ_PRESS)
    void GPZ_Blush(inout lilFragData fd, float press)
    {
        if(_GPZ_BlushColor.a <= 0 || press <= 0) return;
        fd.col.rgb *= lerp(1.0, _GPZ_BlushColor.rgb, _GPZ_BlushColor.a * pow(saturate(press), _GPZ_BlushCurve));
    }
#else
    #define GPZ_Blush(fd, press)
#endif

#if defined(GPZ_USE_REAL) && defined(GPZ_FORWARD_BASE) && !defined(SHADER_API_MOBILE)
    void GPZ_RealView(inout lilFragData fd, float press)
    {
        if(_GPZ_OccDebug < 7.5) return;
        float  m  = saturate(press);
        if(_GPZ_OccDebug < 8.5 && _GPZ_RealFollow < 0.5)
        {
            float4 mk = LIL_SAMPLE_2D(_GPZ_Mask, lil_sampler_linear_repeat, fd.uv0);
            m = saturate(max(mk.b * step(0.5, _GPZ_RealPartB), mk.g * step(0.5, max(_GPZ_RealPartT, _GPZ_RealPartH))));
        }
        float sh = 0.62 + 0.38 * saturate(dot(normalize(fd.N), normalize(fd.V)));
        fd.col.rgb = lerp(float3(0.42, 0.44, 0.5), float3(1.0, 0.16, 0.16), m) * sh;
    }
#else
    #define GPZ_RealView(fd, press)
#endif
