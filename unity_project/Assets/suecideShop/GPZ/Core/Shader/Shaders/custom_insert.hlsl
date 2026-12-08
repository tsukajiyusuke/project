//----------------------------------------------------------------------------------------------------------------------
// GPZ/lilToon 関数本体
// lil_common の後・lil_pass_* の前に include される（パスの #define は済んでいる）。
//----------------------------------------------------------------------------------------------------------------------

// テッセレーション版は、lilToon の lil_tessellation.hlsl の代わりに gpz_tessellation.hlsl（へこみ・もっちりの近くだけ分割）を使う。
// lilToon の方はインクルードガードを先に立てて読ませない（gpz_tessellation.hlsl は lilSubShaderInsertPost でパスの後に読む）
#if defined(LIL_TESSELLATION)
    #define LIL_TESSELLATION_INCLUDED
#endif

// フラグメント処理は本体の ForwardBase だけ
#if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
    #define GPZ_FORWARD_BASE
#endif

// 頂点で法線を作り直すのは、陰影を描く本体のパス（ForwardBase / ForwardAdd）だけ。
// アウトライン（太らせる向き）と影（バイアス）は元の法線で見た目が変わらないので省く（バリアントが多くコンパイルが重いため）
#if (defined(GPZ_FORWARD_BASE) || defined(LIL_PASS_FORWARDADD)) && !defined(LIL_OUTLINE)
    #define GPZ_VERTEX_NORMAL
#endif

// 機能ごとのスイッチ。ビルドの時、GPZ はその機能を使わないマテリアルに GPZ_NO_* のキーワードを付ける（lilCustomShaderInsert.lilblock）。
// キーワードが無ければ全機能。使わない機能のコードはコンパイルされないので、ビルドが速く、シェーダーも軽くなる。
// META（ライトマップのベイク用）のパスでは何もしない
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
#endif

// もっちりの法線をピクセルで作り直すパス
#if defined(GPZ_VERTEX_NORMAL) && defined(GPZ_USE_TOUCH)
    #define GPZ_PIXEL_NORMAL
#endif
// 押し込み強度を使うパス（押し込み部の色・デバッグ表示）
#if defined(GPZ_FORWARD_BASE) && (defined(GPZ_USE_DENT) || defined(GPZ_USE_TOUCH))
    #define GPZ_PRESS
#endif
// つぶれた所の影（板つぶれ専用の色）を使うパス
#if defined(GPZ_FORWARD_BASE) && defined(GPZ_USE_SQUISH)
    #define GPZ_SHADE
#endif

// v2f に足す物。使うパスにだけ足す
#if defined(GPZ_PIXEL_NORMAL)
    // gpzTouch0 = もっちりの、動かす前のワールド位置 + 手の近くの目印。gpzTouch1 = 動かす前のワールド法線 + 押し込み強度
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

// つぶれた所の影の濃さ（板つぶれ）。押し込み強度とは別の色で出すので、別の値で渡す
#if defined(GPZ_SHADE)
    #define GPZ_V2F_SHADE(id)       float gpzShade : TEXCOORD##id;
    #define GPZ_VERT_COPY_SHADE     LIL_V2F_OUT_BASE.gpzShade = gpz_shade;
    #define GPZ_IN_SHADE(i)         i.gpzShade
#else
    #define GPZ_V2F_SHADE(id)
    #define GPZ_VERT_COPY_SHADE
    #define GPZ_IN_SHADE(i)         0.0
#endif

// 頂点: へこみ → 板つぶれ → もっちり → うずもれ。結果は static 変数経由で GPZ_VERT_COPY に渡す
#define GPZ_VERTEX_OS \
    float3 gpzP = positionOS.xyz; \
    gpz_press = GPZ_Dent(gpzP, input.normalOS, input.uv0); \
    gpz_shade = GPZ_Squish(gpzP, input.normalOS, input.uv0); \
    gpz_press = max(gpz_press, GPZ_Touch(gpzP, input.normalOS, input.uv0, gpz_touch0, gpz_touch1)); \
    positionOS.xyz = GPZ_Uzumore(gpzP, input.normalOS, uvMain);

// GPZ_VERTEX_OS → GPZ_VERT_COPY の受け渡し
static float gpz_press = 0;
static float gpz_shade = 0;     // 板つぶれ: つぶれた所の影の濃さ
static float4 gpz_touch0 = 0;   // もっちり: 動かす前のワールド位置 + 手の近くの目印
static float4 gpz_touch1 = 0;   // もっちり: 動かす前のワールド法線

//----------------------------------------------------------------------------------------------------------------------
// 共通
// オブジェクト空間 1 単位のワールド長さ
float GPZ_ObjScale()
{
    return length(mul((float3x3)LIL_MATRIX_M, float3(0, 0, 1)));
}

// アバタースケール（VRChat の身長変更 = ScaleFactor。アニメで書く）。
// SkinnedMeshRenderer の頂点座標にはスケールが焼き込まれるが GPZ の長さは m なので、m 空間に直してから計算する
float GPZ_AvatarScale()
{
    return max(_GPZ_AvatarScale * max(_GPZ_BaseScale, 1e-3), 1e-3);
}

// 体の大きさ ÷ ソケットの大きさ（Armature にスケールを入れているアバター用。ビルド時に書く）。
// 深さの軸（Contact と同じ単位）には掛けず、へこみの半径・深さと影の長さにだけ掛ける
float GPZ_SizeScale()
{
    return max(_GPZ_SizeScale, 1e-3);
}

float3 GPZ_AnyTangent(float3 n)
{
    float3 a = abs(n.y) < 0.99 ? float3(0, 1, 0) : float3(1, 0, 0);
    return normalize(cross(a, n));
}

//----------------------------------------------------------------------------------------------------------------------
// Dent（頂点）
// オブジェクト空間 = 谷間のソケット空間（原点 = 入口、-Z = 奥）。棒は _GPZ_Origin から _GPZ_Axis（奥の向き）へ伸びるカプセル 1 本。
// 通常は _GPZ_Axis = -Z。縦パイズリは Root Bone を動かさず、_GPZ_Origin と _GPZ_Axis をアニメで縦の入口へ向ける
// a = 先端、ab = 先端 → 根本側、invAB2 = 1 / |ab|²
#if defined(GPZ_USE_DENT)
float GPZ_CapsuleStrength(float3 p, float3 n, float3 a, float3 ab, float invAB2, float invR, float sink)
{
    float  t    = saturate(dot(p - a, ab) * invAB2);
    float3 d    = p - (a + ab * t + n * sink);                          // 線分上の最近点（法線方向に沈める）から
    float  dist = length(d);
    float  fall = pow(smoothstep(0.0, 1.0, saturate(1.0 - dist * invR)), _GPZ_DentShape);
    float  inside = lerp(_GPZ_DentInside, 1.0, saturate(dot(n, d) / max(dist, 1e-6)));   // 接触点がメッシュの内側ほど強く
    return fall * inside;
}

// 戻り値: 押し込み強度 ∈ [0,1]（マスク込み）
float GPZ_Dent(inout float3 pOS, inout float3 nOS, float2 uv0)
{
    if(_GPZ_DentEnable < 0.5 || _GPZ_DentOn < 0.5) return 0;

    // 入口から先端までの深さで効きを立ち上げる（_GPZ_DentFadeIn > 0 の時。縦パイズリ: 先端が入るまで凹まない）
    float  fadeIn = _GPZ_DentFadeIn > 0 ? saturate(_GPZ_Reach * _GPZ_TipN / _GPZ_DentFadeIn) : 1.0;
    if(fadeIn <= 0) return 0;

    // 頂点を m 空間へ（押し込み量だけ最後にスケールへ戻す）
    float  s  = GPZ_AvatarScale();
    float3 pM = pOS / s;

    float3 a  = _GPZ_Origin.xyz + _GPZ_Axis.xyz * (_GPZ_Reach * _GPZ_TipN);
    float3 ab = -_GPZ_Axis.xyz * _GPZ_Segment;
    float  invAB2 = 1.0 / max(dot(ab, ab), 1e-8);
    float  z    = GPZ_SizeScale();
    float  R    = _GPZ_DentRadius * z;
    float  sink = _GPZ_DentSink * z;

    // 遠い頂点はマスクも読まずに抜ける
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
        // 接線・従法線方向に eps ずらした 2 点の変形後の位置から法線を作り直す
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

//----------------------------------------------------------------------------------------------------------------------
// Squish（板つぶれ。頂点）
// レイ 3 本（胸から前・腰から後ろ・腰から下）。それぞれ、当たった所にレイと垂直な板があるとみなし、
// 板より先に出ている頂点を板まで押し戻す（縁は Falloff の幅で丸める）。押し戻した分だけ、レイの軸から外へ少し逃がす（Spread）。
// 板の大きさ（Ray.z）の外・マスク（_GPZ_Mask の R）が黒い所は動かさない。
// 計算はワールド座標。胸・腰の「今の位置と向き」は、そこに置いた Contact Receiver が毎フレーム書く行列（Material Contacts の [8] = Receiver 自身）から取る。
// 向きの軸はアバターの向き（X = 右、Y = 上、Z = 前）、軸の長さ = アバターの 1 m（体の大きさ × 身長変更）。
// 行列が来ていない時（エディタ・古い環境）は、ビルド時の姿勢で焼いた値（オブジェクト空間）から同じ物を作る
#if defined(GPZ_USE_SQUISH)
// なめらかな max(x, 0)。k = 丸める幅
float GPZ_SmoothMax0(float x, float k)
{
    if(k <= 1e-5) return max(x, 0.0);
    float h = saturate(0.5 + 0.5 * x / k);
    return x * h + k * h * (1.0 - h);
}

// 胸・腰の枠（ワールド）。o = 位置、X / Y / Z = 軸（長さ = アバターの 1 m）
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
        // VRChat が書いた今の位置・向き
        f.o = m._m03_m13_m23;
        f.X = m._m00_m10_m20;
        f.Y = m._m01_m11_m21;
        f.Z = m._m02_m12_m22;
        f.unit = max(length(f.Z), 1e-5);
    }
    else
    {
        // ビルド時の姿勢（オブジェクト空間）から。SkinnedMeshRenderer は頂点にスケールが焼き込まれるので、身長変更（_GPZ_AvatarScale）を掛ける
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

// 板まで押し戻す（レイ・すりガラス共通）。o = 始点、D = 体 → 板の向き（単位）、over = 板より先に出ている量、
// d = 始点から D の向きに測った距離、lat / r = 軸から横へのずれ、size = 横へ逃がす目安、w = 板の広さの重み、depth = この先は潰さない距離（ワールド）
void GPZ_SquishPush(inout float3 pW, inout float3 nW, float mask, float u, float3 D, float over, float d, float3 lat, float r, float size, float w, float depth, float facing, inout float press, inout float shade)
{
    float fall  = max(_GPZ_SquishFalloff * u, 0.0);
    float k     = saturate(_GPZ_SquishStrength) * w * mask;
    // 始点から depth より先にある物は潰さない（お尻の先の脚など。板を突き抜けているだけの物を巻き込まない）
    k *= 1.0 - smoothstep(depth, depth * 1.25, d);
    k *= lerp(1.0, smoothstep(0.0, 0.4, dot(nW, D)), facing);
    if(k <= 0) return;
    float limit = max(_GPZ_SquishMax * u, 1e-5);
    // 板のずっと向こうにある物（上限より先）は、板を突き抜けているだけなので潰さない
    k *= 1.0 - smoothstep(limit, limit * 1.5, over);
    float s     = GPZ_SmoothMax0(over, fall);
    // 重なった服: 全部を同じ板へ潰すと同じ面に重なってちらつくので、板に近かった物（内側の層）ほど少し奥へ置く。
    // 板から遠かった物（外側の層）はほぼ板の上。板のすぐ近く（5 mm 以内）は、段が付かないように 0 から立ち上げる
    float layer = _GPZ_SquishLayer * u * exp(-s / (0.03 * u)) * saturate(s / (0.005 * u));
    float push  = min((s + layer) * k, limit);
    if(push <= 1e-6) return;

    // 板まで押し戻す + 軸から外へ逃がす（軸の近くは向きが定まらないので弱める）
    float3 off = -D * push;
    if(r > 1e-5) off += (lat / r) * (push * _GPZ_SquishSpread * saturate(r / (size * 0.3)));
#if defined(GPZ_VERTEX_NORMAL)
    // 潰れた所の法線は板の向きへ寄せる
    nW = normalize(lerp(nW, D, saturate(0.5 + 0.5 * over / max(fall, 1e-4)) * k));
#endif
    pW += off;
    press = max(press, saturate(push / limit));
    // つぶれた所の影: _GPZ_SquishShade (m) 潰れた所で一番濃くなる。0 = 付けない
    if(_GPZ_SquishShade > 0) shade = max(shade, saturate(push / (_GPZ_SquishShade * u)));
}

// レイ 1 本ぶん。local = 枠の中での始点（xyz、m）+ この先は潰さない距離（w、m）、dirL = 枠の中での向き、ratio = _Ratio、ray = 長さ / 止まる位置 / 板の半径（m）/ 使う
// facing = 1: 板の方を向いている面だけ潰す（下向きのレイ用。立っている脚の側面・垂れた服を巻き込まない）
void GPZ_SquishRay(inout float3 pW, inout float3 nW, float mask, GPZSquishFrame f, float4 local, float3 dirL, float ratio, float4 ray, float facing, inout float press, inout float shade)
{
    float  u = f.unit;
    float3 o = f.o + f.X * local.x + f.Y * local.y + f.Z * local.z;
    float3 D = (f.X * dirL.x + f.Y * dirL.y + f.Z * dirL.z) / u;
    float3 v = pW - o;
    float  d = dot(v, D);                                              // レイの向きに測った距離
    // 板は ray.y（止まる位置）より近くへは来ない。_GPZ_SquishBias: 服も一緒に潰す時、体（肌）だけ少し奥にする
    float  over = d - (max(ratio * ray.x, ray.y) + _GPZ_SquishBias) * u;   // 板より先に出ている量
    if(over <= -max(_GPZ_SquishFalloff * u, 0.0)) return;

    // 板の大きさ（レイの軸からの距離）
    float3 lat  = v - D * d;
    float  r    = length(lat);
    float  size = max(ray.z * u, 1e-4);
    float  w    = 1.0 - smoothstep(size * 0.7, size, r);
    if(w <= 0) return;
    GPZ_SquishPush(pW, nW, mask, u, D, over, d, lat, r, size, w, max(local.w * u, 1e-4), facing, press, shade);
}

// すりガラス。G = ガラスの Contact Sender の行列（位置 = ガラスの真ん中、Z = 面の向き、X / Y = 面の縦横）。
// 体の始点（local）から見てガラスの向こうへ出ている頂点を、ガラスの面まで押し戻す。ガラスの四角（_GPZ_SquishGlass.xy）の外は動かさない
void GPZ_SquishGlassPush(inout float3 pW, inout float3 nW, float mask, GPZSquishFrame f, float4 local, float4 ray, float4x4 G, float facing, inout float press, inout float shade)
{
    float  u  = f.unit;
    float3 o  = f.o + f.X * local.x + f.Y * local.y + f.Z * local.z;
    float3 g  = G._m03_m13_m23;
    float3 gx = normalize(G._m00_m10_m20);
    float3 gy = normalize(G._m01_m11_m21);
    float3 n  = normalize(G._m02_m12_m22);
    float  s0 = dot(o - g, n);                                         // 始点はガラスのどちら側か
    float3 D  = s0 >= 0 ? -n : n;                                      // 体 → ガラス
    float3 v  = pW - o;
    float  d  = dot(v, D);
    // ガラスは「止まる位置」より近くへは来ない（体の中まで押し込まない）。
    // 止まる面は、ガラスの真ん中から厚さの半分だけ手前（_GPZ_SquishGlass.z = 厚さの半分）
    float  over = d - (max(abs(s0) - _GPZ_SquishGlass.z * u, ray.y * u) + _GPZ_SquishBias * u);
    if(over <= -max(_GPZ_SquishFalloff * u, 0.0)) return;

    // ガラスの四角の中だけ（縁は 2 cm でなめらかに）
    float3 q    = pW - g;
    float  hx   = max(_GPZ_SquishGlass.x * u, 1e-4);
    float  hy   = max(_GPZ_SquishGlass.y * u, 1e-4);
    float  edge = 0.02 * u;
    float  w    = (1.0 - smoothstep(hx - edge, hx, abs(dot(q, gx)))) * (1.0 - smoothstep(hy - edge, hy, abs(dot(q, gy))));
    if(w <= 0) return;
    float3 lat  = v - D * d;
    GPZ_SquishPush(pW, nW, mask, u, D, over, d, lat, length(lat), min(hx, hy), w, max(local.w * u, 1e-4), facing, press, shade);
}

// エディタのプレビュー用のすりガラスの行列。レイ（local / dirL）の上、始点から「(1 − つぶす量) × レイの長さ」の所に、レイに向かい合わせて置く。
// 止まる位置（ray.y）より近くへは置かない（始点ぴったりだと、GPZ_SquishGlassPush の「始点はガラスのどちら側か」が決まらない）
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

// 枠の Receiver が拾った Sender から、すりガラス（タグの 2 番目 = ビット 2）を探す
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

// 戻り値: つぶれた所の影の濃さ ∈ [0,1]（マスク込み。GPZ_SquishShadeApply で色を掛ける）
float GPZ_Squish(inout float3 pOS, inout float3 nOS, float2 uv0)
{
    if(_GPZ_SquishEnable < 0.5) return 0;
    // モード（メニューで 1 つずつ）: 0 = 全部（エディタのプレビュー）、1 = OFF、2 = お胸、3 = お尻、4 = 座り。
    // すりガラスを出している間は + 4（5〜8）。出している間は Raycast を止めるので、レイの板は使わない（止めた時の距離が残っている）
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
    // すりガラスはメニューで選んだ 1 つにだけ効く
    bool gA = glass && mA && _GPZ_SquishRay.w  > 0.5;
    bool gB = glass && mB && _GPZ_SquishRayB.w > 0.5;
    bool gC = glass && mC && _GPZ_SquishRayD.w > 0.5;
    // エディタのプレビューのすりガラス: _GPZ_SquishGlass.w = つぶす量（+ = お胸、− = お尻、0 = 無し。ビルドでは 0）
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
    if(a || gA || pA)
    {
        GPZSquishFrame f = GPZ_SquishFrameOf(_VRChatContact_Transforms_GPZ_SqC[8], _VRChatContact_Data_GPZ_SqC[8], _GPZ_SquishChestPos.xyz, _GPZ_SquishChestX.xyz, _GPZ_SquishChestZ.xyz);
        if(a) GPZ_SquishRay(pW, nW, mask, f, _GPZ_SquishLocal, float3(0, 0, 1), _GPZ_SquishDist, _GPZ_SquishRay, 0.0, press, shade);
        if(gA)
        {
            float4x4 G = 0;
            bool found = false;
            GPZ_SQUISH_FIND_GLASS(GPZ_SqC, G, found)
            if(found) GPZ_SquishGlassPush(pW, nW, mask, f, _GPZ_SquishLocal, _GPZ_SquishRay, G, 0.0, press, shade);
        }
        if(pA) GPZ_SquishGlassPush(pW, nW, mask, f, _GPZ_SquishLocal, _GPZ_SquishRay, GPZ_SquishGlassPreview(f, _GPZ_SquishLocal, _GPZ_SquishRay, float3(0, 0, 1), gpv), 0.0, press, shade);
    }
    if(b || c || gB || gC || pB)
    {
        GPZSquishFrame f = GPZ_SquishFrameOf(_VRChatContact_Transforms_GPZ_SqH[8], _VRChatContact_Data_GPZ_SqH[8], _GPZ_SquishHipPos.xyz, _GPZ_SquishHipX.xyz, _GPZ_SquishHipZ.xyz);
        if(b) GPZ_SquishRay(pW, nW, mask, f, _GPZ_SquishLocalB, float3(0, 0, -1), _GPZ_SquishDistB, _GPZ_SquishRayB, 0.0, press, shade);
        if(c) GPZ_SquishRay(pW, nW, mask, f, _GPZ_SquishLocalD, float3(0, -1, 0), _GPZ_SquishDistD, _GPZ_SquishRayD, 1.0, press, shade);
        if(gB || gC)
        {
            float4x4 G = 0;
            bool found = false;
            GPZ_SQUISH_FIND_GLASS(GPZ_SqH, G, found)
            if(found)
            {
                if(gB) GPZ_SquishGlassPush(pW, nW, mask, f, _GPZ_SquishLocalB, _GPZ_SquishRayB, G, 0.0, press, shade);
                else   GPZ_SquishGlassPush(pW, nW, mask, f, _GPZ_SquishLocalD, _GPZ_SquishRayD, G, 1.0, press, shade);
            }
        }
        if(pB) GPZ_SquishGlassPush(pW, nW, mask, f, _GPZ_SquishLocalB, _GPZ_SquishRayB, GPZ_SquishGlassPreview(f, _GPZ_SquishLocalB, _GPZ_SquishRayB, float3(0, 0, -1), -gpv), 0.0, press, shade);
    }
    if(press <= 0) return 0;

    pOS = lilTransformWStoOS(pW);
#if defined(GPZ_VERTEX_NORMAL)
    nOS = normalize(mul(nW, (float3x3)LIL_MATRIX_M)) * len;   // ワールド → オブジェクト（回転の逆 = 転置）
#endif
    return shade;
}
#else
    #define GPZ_Squish(p, n, uv) 0.0
#endif

//----------------------------------------------------------------------------------------------------------------------
// Touch（もっちり。頂点）
// VRChat の Material Contacts: Contact Receiver が、触れている Sender のワールド行列とタグを配列で書く（SDK 3.10.6〜）。
// 配列の形は公式の仕様どおり: [0..7] = 近い順の Sender、[8] = Receiver 自身（位置 = Receiver、.y = 入っている数）。
// 古い環境・エディタでは配列が 0 のままなので、何もしない。
// ワールド座標で計算する。長さの材質の値は「スケール 1 の時の m」（GPZ_TouchUnit を掛ける）
//
// へこみ方: ざっくりもっちり。指の Sender を点として扱い、点からの距離で、効き半径の中をなだらかにへこませる
//   （近いほど強い。形 = smoothstep を 1.5 乗）。点がメッシュの内側にある頂点ほど強く押す（0.666〜1 倍。棒のへこみと同じ考え方）。
//   深さは depth まで。複数の指は「残り」を掛け合わせる。
//   Receiver のタグは Finger だけ（手のひらは見ない）。指の Sender は片手 4 本（親指なし）なので、両手の 8 本が配列の 8 個に全部入る
#if defined(GPZ_USE_TOUCH)
#define GPZ_TOUCH_MAX 8
#define GPZ_TOUCH_INSIDE 0.666

struct GPZTouchShape
{
    float3 c;       // 点
    float  R;       // 効き半径（ワールド m）
};

// radius = 指の効き半径（ワールド m）
GPZTouchShape GPZ_TouchShape(float4x4 m, float radius)
{
    GPZTouchShape s;
    s.c = m._m03_m13_m23;
    s.R = max(radius, 1e-4);
    return s;
}

// 単位（スケール 1 の時の m → ワールド m）。自分の肌の側の長さに掛ける
float GPZ_TouchUnit()
{
    return GPZ_AvatarScale() * GPZ_SizeScale();
}

// 触っている物があり、p が Receiver の範囲の近くか
bool GPZ_TouchNear(float3 p, float reach, out int nO, out int nS)
{
    nO = clamp(asint(_VRChatContact_Data_GPZ_Touch[GPZ_TOUCH_MAX].y), 0, GPZ_TOUCH_MAX);
    nS = clamp(asint(_VRChatContact_Data_GPZ_TouchSelf[GPZ_TOUCH_MAX].y), 0, GPZ_TOUCH_MAX);
    if(nO + nS <= 0) return false;
    float3 rc = nO > 0 ? _VRChatContact_Transforms_GPZ_Touch[GPZ_TOUCH_MAX]._m03_m13_m23 : _VRChatContact_Transforms_GPZ_TouchSelf[GPZ_TOUCH_MAX]._m03_m13_m23;
    float3 v  = p - rc;
    return dot(v, v) <= reach * reach;
}

// 1 個の手が p をどれだけ押すか（0〜1）を keep に掛ける。n = 外向きの法線
void GPZ_TouchOne(GPZTouchShape s, float3 p, float3 n, inout float keep)
{
    float3 v = p - s.c;
    float  d = length(v);
    if(d >= s.R) return;
    float fall   = smoothstep(0.0, 1.0, 1.0 - d / s.R);
    fall *= sqrt(fall);                                                               // 1.5 乗
    float inside = lerp(GPZ_TOUCH_INSIDE, 1.0, saturate(dot(n, v) / max(d, 1e-6)));   // 点がメッシュの内側ほど強く
    keep *= 1.0 - fall * inside;
}

// 3 点を動かす量（ワールド m、外向きが +）。press = p0 の押し込み強度。法線用の 2 点（p1 / p2）は three の時だけ計算する
// near = p0 の近くに手があるか（効き半径 + 深さ + 2 cm。ピクセルで法線を作り直す目印）
// 他人と自分の手は 1 本のループで回す（j < nO が他人、残りが自分。呼び出しを 1 か所にするとコンパイルが軽い）
float3 GPZ_TouchOffset3(float3 p0, float3 p1, float3 p2, bool three, float3 n, int nO, int nS, float u, out float press, out float near)
{
    float radius = max(_GPZ_TouchRadius * u, 1e-4);
    float depth  = max(_GPZ_TouchDepth * u, 0.0);
    float nearExtra = depth + 0.02 * u;
    float3 keep = 1.0;
    near = 0.0;
    // 本体は展開しない（展開するとバリアントごとのコンパイルが十数倍に重くなる）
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

// 範囲の目安（ワールド m）: Receiver の半径 + 指の効き半径
float GPZ_TouchReach(float u)
{
    return (_GPZ_TouchRange + _GPZ_TouchRadius) * u;
}

// 戻り値: 押し込み強度 ∈ [0,1]。位置だけ動かす（nOS は読むだけ）。
// t0 / t1 = ピクセルで法線を作り直すための、動かす前のワールド位置・法線と目印（t0.w = 1 なら手の近く）
float GPZ_Touch(inout float3 pOS, float3 nOS, float2 uv0, out float4 t0, out float4 t1)
{
    t0 = 0; t1 = 0;
    if(_GPZ_TouchEnable < 0.5 || _GPZ_TouchDepth <= 0) return 0;
    float3 pW = lilTransformOStoWS(pOS);
    float  u  = GPZ_TouchUnit();
    int nO; int nS;
    if(!GPZ_TouchNear(pW, GPZ_TouchReach(u), nO, nS)) return 0;

    float3 nW = normalize(mul((float3x3)LIL_MATRIX_M, nOS));
    // 頂点では位置だけ動かす。法線は、陰影を描くパスではピクセルで作り直し（GPZ_TouchPixelNormal）、
    // アウトラインと影では元の法線のままで見た目が変わらない（頂点で 3 点を計算するとコンパイルが重い）
    float  press, near;
    float3 off = GPZ_TouchOffset3(pW, pW, pW, false, nW, nO, nS, u, press, near);
    t0 = float4(pW, near);
    t1 = float4(nW, 0);
    if(abs(off.x) < 1e-6) return 0;

    // マスク（R）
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
    // ピクセルで法線を作り直す（体メッシュの頂点の間隔は 1 cm くらいあり、頂点の法線だけだと陰影がかくつくため）。
    // 追加のライト（ForwardAdd）でも同じ法線にしないと、そのライトの当たり方だけかくつく
    // 頂点で渡した「動かす前の位置・法線」から、そのピクセルの位置でへこみの傾きを計算し、法線の差を足す。
    // 目印（t0.w）が 0 の三角形（頂点がどれも手から遠い）は何もしない
    void GPZ_TouchPixelNormal(inout lilFragData fd, float4 t0, float4 t1)
    {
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

        // へこみが 0 の所でも置き換える（三角形の中で、元の法線に揃える）
        float3 nn = n;
        if(any(abs(off) > 1e-6))
        {
            float3 q0 = p + n * off.x;
            nn = normalize(cross((p + t * e + n * off.y) - q0, (p + bt * e + n * off.z) - q0));
            nn = dot(nn, n) < 0 ? -nn : nn;
        }
        // fd.origN = 頂点の法線の補間。それをピクセルの法線に置き換え、ノーマルマップ込みの fd.N にも同じ差を足す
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
    }
#else
    #define GPZ_TouchPixelNormal(fd, t0, t1)
#endif

//----------------------------------------------------------------------------------------------------------------------
// うずもれ（カメラがメッシュの内側に入った時、頂点をカメラの前まで押し戻して内側を見えなくする）
// Based on UzumoreShader (jp.sigmal00.uzumore-shader 1.0.20) calcIntrudePos
// MIT License, Copyright (c) 2023 sigmal00 — https://github.com/sigmal00
// 変更点: _UzumoreAmount <= 0 で早期 return、マスクは lil_sampler_linear_repeat で読む（サンプラーを増やさない）
//         マスクは、カメラがめり込んだ頂点でだけ読む（結果は同じ。ほとんどの頂点はテクスチャを読まずに抜ける）
#if defined(GPZ_USE_UZUMORE)
float3 GPZ_Uzumore(float3 pos, float3 normalOS, float2 uv)
{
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
}
#else
    #define GPZ_Uzumore(p, n, uv) (p)
#endif

//----------------------------------------------------------------------------------------------------------------------
// フラグメント（本体 ForwardBase のみ）
#if defined(GPZ_USE_OCC)
    // BEFORE_SHADOW で 1 回だけ計算し、陰影注入・色乗算・デバッグで使う
    static float gpz_vis = 1;   // 1 = 遮蔽なし
    static float gpz_ao = 1;
    static float gpz_cs = 1;
    static float gpz_rod = 1;
    static float gpz_depthState = 0; // 0 = 計算していない / 1 = 深度あり / -1 = 深度テクスチャが無い
    static float gpz_fade = 1;       // カメラ距離のフェード（1 = 近い、0 = 消える距離）。AO・CS の回数もこれで減らす

    #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED) || defined(UNITY_SINGLE_PASS_STEREO)
        #define GPZ_EYE_INDEX ((float)unity_StereoEyeIndex)
    #else
        #define GPZ_EYE_INDEX 0.0
    #endif

    // クリップ座標 → SV_Position 規約のピクセル座標
    float2 GPZ_ClipToPixel(float4 c, bool flipY)
    {
        float2 uv = c.xy / c.w * 0.5 + 0.5;
        if(flipY) uv.y = 1.0 - uv.y;
        return uv * LIL_SCREENPARAMS.xy;
    }

    // 計算したピクセル座標と SV_Position の差（全サンプルに足す）。差が画面の半分以上なら Y を反転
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

    // GPZ_ReadDepth の前に 1 回呼ぶ。戻り値 = 深度テクスチャがあるか（寸法で判定）。
    // 範囲チェックは目のローカル座標（gpz_eyeOrigin 基準）で行う
    static float2 gpz_eyeOrigin = 0;
    static float2 gpz_invDepthSize = 0;
    bool GPZ_SetupDepth(float2 fragPx)
    {
        gpz_eyeOrigin = float2(floor(fragPx.x / LIL_SCREENPARAMS.x) * LIL_SCREENPARAMS.x, 0);
        #if defined(SHADER_API_D3D9) || defined(SHADER_TARGET_SURFACE_ANALYSIS)
            gpz_invDepthSize = 1.0 / LIL_SCREENPARAMS.xy;
            return LIL_ENABLED_DEPTH_TEX; // GetDimensions が無い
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
    }

    // ループ用: クリップ座標 → 深度テクスチャの UV は、ループの外で決まる 1 次式（uv = cs.xy / cs.w * S + O）。
    // GPZ_ClipToPixel（flipY）・中心の補正 corr・lilCameraDepthTexel（上下反転）・テクセル → UV は、どれも成分ごとの 1 次式なので、
    // 2 点（NDC の 0 と 1）で写して S と O を求める
    void GPZ_DepthUVTransform(bool flipY, float2 corr, out float2 S, out float2 O)
    {
        float2 p0 = GPZ_ClipToPixel(float4(0, 0, 0, 1), flipY) + corr;
        float2 p1 = GPZ_ClipToPixel(float4(1, 1, 0, 1), flipY) + corr;
        O = lilCameraDepthTexel(p0) * gpz_invDepthSize;
        S = lilCameraDepthTexel(p1) * gpz_invDepthSize - O;
    }

    // ループ用の深度の読み込み（線形深度）。画面外・空のチェックはしない:
    // 画面外は point_clamp で端の値になり、空（遠平面）は線形化すると遠い値になって、どちらも AO / CS の判定から外れる
    float GPZ_ReadDepthUV(float2 uv)
    {
        float raw = LIL_SAMPLE_SCREEN_LOD(_CameraDepthTexture, gpz_sampler_point_clamp, uv, 0).r;
        return LIL_TO_LINEARDEPTH(raw, uv * LIL_SCREENPARAMS.xy);
    }

    // smoothstep(0, 1, x)。割り算はループの外で x の倍率と足す値にしておく
    float GPZ_Smooth01(float x)
    {
        x = saturate(x);
        return x * x * (3.0 - 2.0 * x);
    }

    // 線形深度（視点からの距離）。px は SV_Position 規約。目の画面外・空（遠平面）は大きな値 = 遮蔽なし（デバッグ表示用）
    float GPZ_ReadDepth(float2 px)
    {
        float2 lp = px - gpz_eyeOrigin;
        if(any(lp < 0) || any(lp >= LIL_SCREENPARAMS.xy)) return 1e6;
        // 正規化 UV で読む。ループ内なので LOD 0 固定
        float2 uv = lilCameraDepthTexel(px) * gpz_invDepthSize;
        float raw = LIL_SAMPLE_SCREEN_LOD(_CameraDepthTexture, gpz_sampler_point_clamp, uv, 0).r;
        #if UNITY_REVERSED_Z
            if(raw <= 1e-6) return 1e6;
        #else
            if(raw >= 1.0 - 1e-6) return 1e6;
        #endif
        return LIL_TO_LINEARDEPTH(raw, lp);
    }

    // Interleaved Gradient Noise
    float GPZ_IGN(float2 px)
    {
        return frac(52.9829189 * frac(dot(px, float2(0.06711056, 0.00583715))));
    }

    // 2x2 ピクセル（GPU の quad）の中での位置。0/1
    float2 GPZ_QuadPos(float2 px)
    {
        return step(0.5, frac(px * 0.5));
    }

    // 2x2 ピクセルの結果を ddx/ddy で集めて加重平均する（後処理ブラーの代わり）。
    // v = 値、k = 計算した画素なら 1。k を掛けた値と k を同時に微分して、計算していない画素は重みから外す。
    // 行 0 / 行 1 の値を ddy で、その各列を ddx で取り出す。粗い微分（coarse）の GPU では列 0 の値しか見えないが、
    // 取れる値は常に quad 内の画素の値なので破綻しない。quad の並びが想定と違って重みが負になった項は捨てる。
    // 分岐の外で呼ぶこと（全レーンが同じ場所で微分する）
    float2 GPZ_QuadShare(float2 v, float k, float2 px)
    {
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
    }

    // SSAO: 法線向きの円盤（中心寄りほど法線方向へ持ち上げる）をクリップ空間の線形結合でサンプルする
    // rot = 回転 [0,1)（ノイズ回転込み）、u = 半径の位相 [0,1)（0.5 = 等面積の中央）
    // 斜めの面の自動バイアス（線形深度、m）: 1 ピクセルぶん横にずれた時の、面の奥行きの変わり方。
    // 深度テクスチャは 1 ピクセルに奥行き 1 つなので、斜めに見る丸い面では自分の面を遮蔽物と取り違えてまだらになる。その分だけ判定をゆるめる
    float GPZ_SlopeBias(lilFragData fd, float4 cC)
    {
        if(_GPZ_OccSlopeBias < 0.5) return 0;
        float  pxW = cC.w * 2.0 / max(LIL_SCREENPARAMS.y * abs(LIL_MATRIX_P._m11), 1e-4);   // 1 ピクセルのワールドの幅
        float3 V   = normalize(_WorldSpaceCameraPos.xyz - fd.positionWS);
        float  nv  = max(abs(dot(fd.N, V)), 0.1);
        return pxW * sqrt(saturate(1.0 - nv * nv)) / nv;
    }

    float GPZ_SSAO(lilFragData fd, float objScale, float rot, float u, float4 cC, float2 corr, bool flipY, float slope)
    {
        int    n    = (int)clamp(_GPZ_AOSamples, 1, 48);   // 48 = ⚠撮影用⚠
        n = min(n, max(2, (int)ceil(n * gpz_fade)));                // 薄くなり始める距離から、消える距離にかけて回数を減らす（最小 2）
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

        // 黄金角ずつ回す（sincos はループの外で 1 回）
        float2 dir, rotStep;
        sincos(rot * 6.2831853, dir.y, dir.x);
        sincos(2.39996323, rotStep.y, rotStep.x);

        // やわらかさ（_GPZ_AOSoft）: 裏に入った深さで暗くなる幅を広げ（最大 3 倍）、遠いサンプルほど軽く数える（縁がなだらかになる）
        float  soft  = saturate(_GPZ_AOSoft);
        float  ramp  = R * (1.0 + 2.0 * soft);
        // smoothstep の割り算をループの外へ（diff × 倍率 + 足す値）
        float  inRamp = 1.0 / ramp;
        float  rejS   = 1.0 / (r1 - r0);
        float  rejO   = -r0 * rejS;
        float2 uvS, uvO;
        GPZ_DepthUVTransform(flipY, corr, uvS, uvO);
        float ao = 0, wsum = 0;
        [loop] for(int i = 0; i < n; i++)
        {
            float  t   = ((float)i + u) * invN;
            float  rad = t * (2.0 - t);                              // ほぼ等面積（sqrt の代わり）
            float4 cs  = cC + (cT * dir.x + cB * dir.y) * rad + cN * (1.0 - rad);
            float  d   = GPZ_ReadDepthUV(cs.xy * rcp(cs.w) * uvS + uvO);
            float  diff = cs.w - d - bias;                           // 正 = サンプル点が手前の面の裏にある
            float  w   = 1.0 - soft * 0.75 * rad * rad;              // 中心寄りのサンプルを重く
            ao   += w * GPZ_Smooth01(diff * inRamp) * (1.0 - GPZ_Smooth01(diff * rejS + rejO));  // 遠すぎる遮蔽物は棄却（ハロー防止）
            wsum += w;
            dir = float2(dir.x * rotStep.x - dir.y * rotStep.y, dir.x * rotStep.y + dir.y * rotStep.x);
        }
        return pow(saturate(1.0 - ao / max(wsum, 1e-4)), _GPZ_AOPower);
    }

    // Contact Shadow: 光の方向へクリップ空間でレイマーチし、最初に深度の裏へ入った所で遮蔽。noise = ステップの位相 [0,1)
    // やわらかさ（_GPZ_CSSoft、0 = 従来のくっきりした影）: 光に大きさがあるように、レイの向きをピクセルごとに円錐（最大 約 20°）の中でずらす
    // （2x2 の平均で混ざって半影になる）。ぶつかった所が遠いほど薄くし、裏に入った深さでなだらかに濃くする
    float GPZ_ContactShadow(lilFragData fd, float3 L, float objScale, float noise, float4 cC, float2 corr, bool flipY, float slope)
    {
        int    n    = (int)clamp(_GPZ_CSSteps, 1, 32);
        n = min(n, max(2, (int)ceil(n * gpz_fade)));                // AO と同じく、遠いほど回数を減らす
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
        float  ramp = soft * 0.01 * objScale;                         // 深さでなだらかにする幅（m）
        float  inRamp = 1.0 / max(ramp, 1e-5);
        float2 uvS, uvO;
        GPZ_DepthUVTransform(flipY, corr, uvS, uvO);

        float occ = 0;
        [loop] for(int i = 0; i < n; i++)
        {
            float  t  = ((float)i + noise) * invN;
            float4 cs = cC + cL * t;
            float  d  = GPZ_ReadDepthUV(cs.xy * rcp(cs.w) * uvS + uvO);
            float  diff = cs.w - d - bias;
            if(diff > th && diff < rej)
            {
                float hit = 1.0 - GPZ_Smooth01(t * (1.0 / 0.3) - (0.7 / 0.3));  // 遠いヒットは薄く（smoothstep(0.7, 1, t)）
                if(soft <= 0) { occ = hit; break; }
                hit *= saturate((diff - th) * inRamp);                // 深く入っているほど濃く
                hit *= 1.0 - soft * 0.7 * t;                          // ぶつかった所が遠いほど薄く（ボケる）
                occ = max(occ, hit);
            }
        }
        return lerp(1.0 - occ, 1.0, (1.0 - saturate(dot(fd.N, L))) * _GPZ_CSNormalBias);  // 光を向いていない面では弱める
    }

    // 線分 p1→q1 と p2→q2 の最短距離と最近点のパラメータ s, t ∈ [0,1]（Ericson "Real-Time Collision Detection" 5.1.9）。p1 == q1 なら点と線分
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

    // 棒の影（深度テクスチャ不要）: 棒 = ソケット軸上のカプセル（先端から根本側へ _GPZ_RodLength）。
    // p = オブジェクト空間の位置、Lws = 光の方向
    float GPZ_RodShadow(lilFragData fd, float3 p, float3 Lws)
    {
        if(_GPZ_RodEnable < 0.5 || _GPZ_DentOn < 0.5 || _GPZ_TipN < 0) return 1;
        p /= GPZ_AvatarScale();   // m 空間で判定
        float3 n  = normalize(mul((float3x3)LIL_MATRIX_I_M, fd.N));
        float3 L  = normalize(mul((float3x3)LIL_MATRIX_I_M, Lws));
        float3 a  = _GPZ_Origin.xyz + _GPZ_Axis.xyz * (_GPZ_Reach * _GPZ_TipN);
        float3 b  = a - _GPZ_Axis.xyz * _GPZ_RodLength;
        float  R  = _GPZ_RodRadius;
        float  R1 = R + _GPZ_RodSoft;

        // 接触: 棒に近い面ほど暗く
        float s, t;
        float dP = GPZ_SegSegDist(p, p, a, b, s, t);
        float contact = 1.0 - smoothstep(R, R1, dP);

        // 落ち影: 面から光の方へ伸ばした線分が棒に当たるか。遠くで当たるほど薄く
        float3 q  = p + n * _GPZ_CSBias;
        float  dC = GPZ_SegSegDist(q, q + L * _GPZ_RodReach, a, b, s, t);
        float  cast = (1.0 - smoothstep(R, R1, dC)) * (1.0 - smoothstep(0.6, 1.0, s));
        cast *= 1.0 - (1.0 - saturate(dot(fd.N, Lws))) * _GPZ_CSNormalBias;

        return (1.0 - cast * _GPZ_RodIntensity) * (1.0 - contact * _GPZ_RodAO);
    }

    // ソケット軸（入口 → reach 奥の線分）からの距離（オブジェクト空間）
    // _GPZ_OccAxisA.w = 1 の時は A → B の線分（縦パイズリ: _GPZ_Origin が縦の入口へ動くので、通常の軸をそのまま渡す）
    float GPZ_AxisDistance(float3 p)
    {
        p /= GPZ_AvatarScale();   // m 空間で判定
        bool   custom = _GPZ_OccAxisA.w > 0.5;
        float3 a  = custom ? _GPZ_OccAxisA.xyz : _GPZ_Origin.xyz;
        float3 ab = custom ? _GPZ_OccAxisB.xyz - _GPZ_OccAxisA.xyz : float3(0, 0, -_GPZ_Reach);
        float  t  = saturate(dot(p - a, ab) / max(dot(ab, ab), 1e-8));
        return length(p - (a + ab * t));
    }

    // 早期 return は使わない: 最後の GPZ_QuadShare（ddx/ddy）を quad の全レーンが同じ場所で通る必要がある
    void GPZ_ComputeOcclusion(inout lilFragData fd)
    {
        gpz_vis = 1.0; gpz_ao = 1.0; gpz_cs = 1.0; gpz_rod = 1.0; gpz_depthState = 0;
        bool run = _GPZ_OccEnable > 0.5;
        #if LIL_RENDER == 2
            // 半透明: アルファが _SubpassCutoff 未満の画素は深度に写っていないので遮蔽が出ない。タップしない
            run = run && fd.col.a >= _SubpassCutoff;
        #endif
        // 汎用モード: 谷間の範囲・棒の影は使わず、長さは _GPZ_UnitScale × 身長変更（_GPZ_AvatarScale）で合わせる。
        // _GPZ_AvatarScale は骨のある SkinnedMeshRenderer にだけ書く（MeshRenderer・骨の無い物は行列から分かるので 1 のまま）
        bool generic = _GPZ_OccMode > 0.5;
        float objScale = max(GPZ_ObjScale() * (generic ? _GPZ_UnitScale * max(_GPZ_AvatarScale, 1e-3) : GPZ_AvatarScale() * GPZ_SizeScale()), 1e-4);

        float weight = 0;
        float fade = 1.0;
        float computed = 0;   // 1 = この画素で深度ベースを計算した
        if(run)
        {
            // マスク（G）とソケット軸からの範囲は全部の影に共通。マスクが無いマテリアル（GPZ_NO_MASK、ビルドで付く）は G を読まない
            #if defined(GPZ_NO_MASK)
                weight = 1.0;
            #else
                weight = LIL_SAMPLE_2D(_GPZ_Mask, lil_sampler_linear_repeat, fd.uvMain).g;
            #endif
            float3 pOS = 0;
            if(!generic)
            {
                pOS = mul(LIL_MATRIX_I_M, float4(fd.positionWS, 1)).xyz;
                if(_GPZ_OccRange > 0) weight *= 1.0 - smoothstep(_GPZ_OccRange * 0.8, _GPZ_OccRange, GPZ_AxisDistance(pOS) / GPZ_SizeScale());
            }
            if(weight > 0.001)
            {
                // Custom はオブジェクト空間の向き（汎用モードはビルド時に Root Bone ローカルへ変換済み）
                float3 L = _GPZ_CSLightMode < 0.5 ? fd.L : normalize(mul((float3x3)LIL_MATRIX_M, _GPZ_CSDir.xyz));
                if(!generic) gpz_rod = GPZ_RodShadow(fd, pOS, L);

                // 深度ベース（SSAO / Contact Shadow）。カメラから遠いほど薄く
                if(!GPZ_SetupDepth(fd.positionCS.xy)) gpz_depthState = -1;
                else
                {
                    float dist = fd.positionCS.w / objScale;
                    fade = 1.0 - smoothstep(_GPZ_OccFade.x, max(_GPZ_OccFade.y, _GPZ_OccFade.x + 1e-3), dist);
                    fade = max(fade, _GPZ_EditorNoFade);   // Unity の Scene ビューだけ薄くしない（GPZSceneViewFade.cs が 1 を入れる。VRChat では 0）
                    // 撮影用・⚠撮影用⚠（16 より上はこの 2 つの品質でだけ入る）は、距離で薄くしない・回数も減らさない
                    if(_GPZ_AOSamples > 16.5 || _GPZ_CSSteps > 16.5) fade = 1.0;
                    gpz_fade = fade;
                    if(weight * fade > 0.001)
                    {
                        gpz_depthState = 1;
                        computed = 1;
                        float4 cC = mul(LIL_MATRIX_VP, float4(fd.positionWS, 1));
                        bool flipY;
                        float2 corr = GPZ_CenterCorrection(cC, fd.positionCS.xy, flipY);
                        // サンプルの位相。Smooth: 2x2 の 4 画素で回転 1/4 ずつ・半径の位相もずらし、ノイズは quad 単位
                        //（後で 4 画素を平均するので実質 4 倍のサンプル）。Off: 従来どおり画素ごとのノイズ
                        float rot, u, csNoise;
                        if(_GPZ_OccSmooth > 0.5)
                        {
                            float2 q = GPZ_QuadPos(fd.positionCS.xy);
                            float  qn = GPZ_IGN(floor(fd.positionCS.xy * 0.5) + GPZ_EYE_INDEX * 1.618);
                            rot     = frac(qn * _GPZ_AOJitter + (q.x + 2.0 * q.y) * 0.25);
                            u       = (q.y + 2.0 * q.x + 0.5) * 0.25;
                            csNoise = frac(qn + u);
                        }
                        else
                        {
                            float noise = GPZ_IGN(fd.positionCS.xy + GPZ_EYE_INDEX * 1.618);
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

        // 2x2 共有（分岐の外）。計算していない画素は重み 0 で入り、自分の値も変えない
        float2 quadAvg = GPZ_QuadShare(float2(gpz_ao, gpz_cs), computed, fd.positionCS.xy);
        if(_GPZ_OccSmooth > 0.5 && computed > 0.5) { gpz_ao = quadAvg.x; gpz_cs = quadAvg.y; }

        float depthVis = 1.0;
        if(computed > 0.5) depthVis = lerp(1.0, saturate(lerp(1.0, gpz_ao, _GPZ_AOIntensity)) * saturate(lerp(1.0, gpz_cs, _GPZ_CSIntensity)), fade);
        gpz_vis = lerp(1.0, gpz_rod * depthVis, weight);
    }

    // トゥーン陰影に注入できるか（できなければ色乗算）
    bool GPZ_ToonAvailable()
    {
        #if defined(LIL_FEATURE_SHADOW)
            return _UseShadow;
        #else
            return false;
        #endif
    }

    // lns = N·L·0.5+0.5 が lns × vis になるよう、法線を光の方向へずらす（origN も同じだけ）
    void GPZ_BendNormal(inout lilFragData fd)
    {
        if(gpz_vis >= 0.999 || abs(_GPZ_OccApply - 1) < 0.5 || _GPZ_OccApply > 2.5) return;  // Color / 色トレス風では曲げない
        float3 N1 = fd.N;
        #if defined(LIL_FEATURE_NORMAL_1ST) || defined(LIL_FEATURE_NORMAL_2ND)
            N1 = lerp(fd.origN, fd.N, _ShadowNormalStrength);
        #endif
        float d  = dot(fd.L, N1);
        float ln = saturate(d * 0.5 + 0.5);
        float dT = 2.0 * ln * gpz_vis - 1.0;
        float3 delta = fd.L * (dT - d);
        fd.N += delta;
        fd.origN += delta;
    }

    // 色乗算（エミッションの前）。Color / Both モード、または Toon が使えない時。色トレス風もここ
    void GPZ_ApplyColor(inout lilFragData fd)
    {
        if(gpz_vis >= 0.999) return;
        // 色トレス風: 影の色 = そのピクセルのアルベド（テクスチャ × メインカラー）の彩度を上げて暗くした色。
        // 今の色の明るさ（ライト込み）を保ったまま、その色へ寄せる（色トレスの線の色と同じ考え方）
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

    // デバッグ表示（0 Off / 1 AO / 2 CS / 3 Dent / 4 Depth / 5 Rod / 6 Stereo / 7 Stereo2）。
    // 計算していない画素は暗い青、深度テクスチャが無い時はマゼンタ
    void GPZ_Debug(inout lilFragData fd, float press)
    {
        if(_GPZ_OccDebug < 0.5) return;
        bool hasDepth = GPZ_SetupDepth(fd.positionCS.xy);
        float3 none = gpz_depthState < 0 ? float3(1, 0, 1) : float3(0.15, 0.15, 0.3);
        if(abs(_GPZ_OccDebug - 1) < 0.5)      fd.col.rgb = gpz_depthState > 0 ? gpz_ao.xxx : none;
        else if(abs(_GPZ_OccDebug - 2) < 0.5) fd.col.rgb = gpz_depthState > 0 ? gpz_cs.xxx : none;
        else if(abs(_GPZ_OccDebug - 3) < 0.5) fd.col.rgb = lerp(float3(0.2, 0.2, 0.25), float3(1, 0.1, 0.1), saturate(press));
        else if(abs(_GPZ_OccDebug - 5) < 0.5) fd.col.rgb = gpz_rod.xxx;
        else if(abs(_GPZ_OccDebug - 4) < 0.5)
        {
            // 25cm 周期の縞 = 線形深度
            if(!hasDepth) { fd.col.rgb = float3(1, 0, 1); return; }
            float d = GPZ_ReadDepth(fd.positionCS.xy);
            fd.col.rgb = d > 1e5 ? float3(0, 0, 0.5) : frac(d * 4.0).xxx * 0.8 + 0.2 * saturate(1 - d / 5.0);
        }
        else if(abs(_GPZ_OccDebug - 6) < 0.5)
        {
            // 自分の画素の深度と自分の距離の比較。
            // 緑 = 一致 / 黄 = 一致するが計算位置と SV_Position が 2px 以上ずれる / 赤 = 不一致 / 青 = 画面外・空。右目は暗い斜め縞
            if(!hasDepth) { fd.col.rgb = float3(1, 0, 1); return; }
            float d = GPZ_ReadDepth(fd.positionCS.xy);
            bool flipY;
            float2 corr = GPZ_CenterCorrection(mul(LIL_MATRIX_VP, float4(fd.positionWS, 1)), fd.positionCS.xy, flipY);
            float3 c = d > 1e5 ? float3(0.1, 0.2, 1)
                     : abs(d - fd.positionCS.w) > 0.03 ? float3(1, 0.1, 0.1)
                     : length(corr) > 2.0 ? float3(1, 0.9, 0.1) : float3(0.1, 1, 0.2);
            float stripe = GPZ_EYE_INDEX > 0.5 && frac((fd.positionCS.x + fd.positionCS.y) / 16.0) < 0.5 ? 0.35 : 1.0;
            fd.col.rgb = c * stripe;
        }
        else if(abs(_GPZ_OccDebug - 7) < 0.5)
        {
            // 深度テクスチャの中身（縞）を寸法の判定色で染める。
            // 白 = 画面と同寸 / 黄 = 横 2 倍（左右並び）/ 橙 = 横半分 / 赤 = その他 / 紫 = 配列なのに 1 枚。縞なし: 暗い青 = 空、シアン = 範囲外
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
    }
#else
    #define GPZ_ComputeOcclusion(fd)
    #define GPZ_BendNormal(fd)
    #define GPZ_ApplyColor(fd)
    #define GPZ_Debug(fd, press)
#endif

//----------------------------------------------------------------------------------------------------------------------
// GPZ_Light（影を軽くする疑似ライト。最大 3 つ。フラグメント、本体 ForwardBase のみ）
// 本物のライトではない。ライトの円すいの中で、こちらを向いている面の「照らす量」（0〜1）を出し、
// その分だけ トゥーンの影（N·L）を明るい側へ押し戻し、落ち影（fd.attenuation）を弱める。色は足さない。
// 位置・向きは、ビルド時に Root Bone（= オブジェクト空間）の向き・アバターの m で焼いてある。
// _GPZ_LightUnit = オブジェクト空間の 1 m あたりの長さ。体は _GPZ_AvatarScale（身長変更）も掛かる
#if defined(GPZ_USE_LIGHT)
    static float gpz_light = 0;   // 照らす量。0 = 当たっていない

    float GPZ_LightOne(float3 p, float3 n, float4 pos, float4 dir, float4 prm)
    {
        if(prm.x <= 0) return 0;
        float3 v  = p - pos.xyz;
        float  d  = length(v);
        float3 vd = v / max(d, 1e-5);
        float cone = smoothstep(dir.w, max(prm.y, dir.w + 1e-4), dot(vd, dir.xyz));   // 円すいの中か（ふちはなだらか）
        float dist = 1.0 - smoothstep(pos.w * prm.z, pos.w, d);                       // 距離で弱まる
        float face = smoothstep(-0.25, 0.35, dot(n, -vd));                            // 面がライトの方を向いているか
        return prm.x * cone * dist * face;
    }

    void GPZ_ComputeLight(lilFragData fd)
    {
        gpz_light = 0;
        if(_GPZ_LightEnable < 0.5) return;
        float  u = max(_GPZ_LightUnit * max(_GPZ_AvatarScale, 1e-3), 1e-4);
        float3 p = mul(LIL_MATRIX_I_M, float4(fd.positionWS, 1)).xyz / u;
        float3 n = normalize(mul(fd.N, (float3x3)LIL_MATRIX_M));   // ワールド → オブジェクト（回転の逆 = 転置）
        float a0 = GPZ_LightOne(p, n, _GPZ_LightPos0, _GPZ_LightDir0, _GPZ_LightPrm0);
        float a1 = GPZ_LightOne(p, n, _GPZ_LightPos1, _GPZ_LightDir1, _GPZ_LightPrm1);
        float a2 = GPZ_LightOne(p, n, _GPZ_LightPos2, _GPZ_LightDir2, _GPZ_LightPrm2);
        // 重なった所だけ明るく浮かないように、足さずに「残り」を掛け合わせる
        gpz_light = 1.0 - (1.0 - saturate(a0)) * (1.0 - saturate(a1)) * (1.0 - saturate(a2));
    }

    // lilGetShading の前: N·L·0.5+0.5 を明るい側（1）へ寄せるように法線を光の方へずらし、落ち影の割合を弱める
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

    // プレビュー用: 照らす量を黄色で見せる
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

#if defined(GPZ_SHADE)
    // つぶれた所の影（板つぶれ専用の色。深く潰れた所ほど濃く = 2 乗）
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
    // 押し込み部の色味（明部・暗部の両方に効くよう albedo 確定前に掛ける）
    void GPZ_Blush(inout lilFragData fd, float press)
    {
        if(_GPZ_BlushColor.a <= 0 || press <= 0) return;
        fd.col.rgb *= lerp(1.0, _GPZ_BlushColor.rgb, _GPZ_BlushColor.a * pow(saturate(press), _GPZ_BlushCurve));
    }
#else
    #define GPZ_Blush(fd, press)
#endif
