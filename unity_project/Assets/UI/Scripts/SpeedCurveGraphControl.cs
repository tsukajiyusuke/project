using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRGame.UI
{
    /// <summary>
    /// The 5 supported speed-acceleration transition curves for Tab 1 (自動遷移).
    /// </summary>
    public enum SpeedCurveType
    {
        SCurve = 0,          // 1/5: S字カーブ
        GradualAccel = 1,    // 2/5: 徐々に加速
        LateSharpAccel = 2,  // 3/5: 後半急加速
        SteppedAccel = 3,    // 4/5: 階段式に加速
        LinearAccel = 4      // 5/5: 一定速度で加速
    }

    /// <summary>
    /// Renders an anti-aliased procedural velocity transition curve graph (axes, grid, dashed peak line,
    /// soft champagne-gold gradient fill, and glowing gold curve stroke) with dynamic min/max BPM labels.
    /// </summary>
    public class SpeedCurveGraphControl : MonoBehaviour
    {
        public const int CurveTypeCount = 5;

        private const int TexWidth = 340;
        private const int TexHeight = 146;

        [Header("UI References")]
        [SerializeField] private RawImage graphRawImage;
        [SerializeField] private TMP_Text maxBpmLabel;
        [SerializeField] private TMP_Text minBpmLabel;

        [Header("Current State")]
        [SerializeField] private SpeedCurveType currentCurve = SpeedCurveType.SCurve;
        [SerializeField] private float displayMinBpm = 70f;
        [SerializeField] private float displayMaxBpm = 140f;

        private Texture2D _graphTexture;
        private Color32[] _pixelBuffer;
        private float[] _sampledY;
        private SpeedCurveType _renderedCurve = (SpeedCurveType)(-1);
        private bool _renderedFlat;

        public SpeedCurveType CurrentCurve => currentCurve;

        public static string GetCurveDisplayName(SpeedCurveType curve)
        {
            switch (curve)
            {
                case SpeedCurveType.SCurve: return UiLocalizationManager.Get("auto_transition.curves.s_curve", "S字カーブ");
                case SpeedCurveType.GradualAccel: return UiLocalizationManager.Get("auto_transition.curves.gradual_accel", "徐々に加速");
                case SpeedCurveType.LateSharpAccel: return UiLocalizationManager.Get("auto_transition.curves.late_sharp_accel", "後半急加速");
                case SpeedCurveType.SteppedAccel: return UiLocalizationManager.Get("auto_transition.curves.stepped_accel", "階段式に加速");
                case SpeedCurveType.LinearAccel: return UiLocalizationManager.Get("auto_transition.curves.linear_accel", "一定速度で加速");
                default: return UiLocalizationManager.Get("auto_transition.curves.s_curve", "S字カーブ");
            }
        }

        /// <summary>
        /// Evaluates normalized acceleration progress in [0, 1] for normalized time u in [0, 1].
        /// </summary>
        public static float EvaluateNormalized(SpeedCurveType curve, float u)
        {
            u = Mathf.Clamp01(u);
            switch (curve)
            {
                case SpeedCurveType.SCurve:
                    return 0.5f - 0.5f * Mathf.Cos(Mathf.PI * u);

                case SpeedCurveType.GradualAccel:
                    return u * u;

                case SpeedCurveType.LateSharpAccel:
                {
                    float u2 = u * u;
                    return u2 * u2 * u; // u^5: stays low in first half, surges steeply in latter half
                }

                case SpeedCurveType.SteppedAccel:
                {
                    // 5 plateaus (0.00, 0.25, 0.50, 0.75, 1.00) with crisp smoothstep risers at 0.2, 0.4, 0.6, 0.8
                    const int steps = 4;
                    float scaled = u * steps;
                    int idx = Mathf.Min(steps - 1, Mathf.FloorToInt(scaled));
                    float frac = scaled - idx;
                    // Hold flat plateau from 0..0.78 of each segment, smoothstep riser over 0.78..0.94, flat 0.94..1.0
                    float riser = Mathf.Clamp01((frac - 0.76f) / 0.16f);
                    riser = riser * riser * (3f - 2f * riser);
                    return Mathf.Clamp01((idx + riser) / steps);
                }

                case SpeedCurveType.LinearAccel:
                    return u;

                default:
                    return u;
            }
        }

        private void Awake()
        {
            RefreshGraph(forceRedraw: true);
        }

        private void OnEnable()
        {
            if (_graphTexture == null)
                RefreshGraph(forceRedraw: true);
        }

        private void OnDestroy()
        {
            if (_graphTexture != null)
            {
                if (Application.isPlaying)
                    Destroy(_graphTexture);
                else
                    DestroyImmediate(_graphTexture);
                _graphTexture = null;
            }
        }

        public void SetState(SpeedCurveType curve, float minBpm, float maxBpm, bool forceRedraw = false)
        {
            currentCurve = curve;
            displayMinBpm = Mathf.Clamp(minBpm, 0f, 999f);
            displayMaxBpm = Mathf.Max(displayMinBpm, Mathf.Clamp(maxBpm, 0f, 999f));
            RefreshGraph(forceRedraw);
        }

        public void RefreshGraph(bool forceRedraw = false)
        {
            if (minBpmLabel != null)
                minBpmLabel.text = Mathf.RoundToInt(displayMinBpm).ToString(CultureInfo.InvariantCulture);

            if (maxBpmLabel != null)
            {
                string maxStr = Mathf.RoundToInt(displayMaxBpm).ToString(CultureInfo.InvariantCulture);
                UiLocalizationManager.ApplyText(maxBpmLabel, UiLocalizationManager.Format("auto_transition.max_bpm_axis_format", "{0} BPM", maxStr));
            }

            bool isFlat = Mathf.Abs(displayMaxBpm - displayMinBpm) < 0.5f;
            if (!forceRedraw && _graphTexture != null && _renderedCurve == currentCurve && _renderedFlat == isFlat)
            {
                if (graphRawImage != null && graphRawImage.texture != _graphTexture)
                    graphRawImage.texture = _graphTexture;
                return;
            }

            EnsureTextureAllocated();
            RenderCurvePixels(currentCurve, isFlat);
            _renderedCurve = currentCurve;
            _renderedFlat = isFlat;

            if (graphRawImage != null)
            {
                graphRawImage.texture = _graphTexture;
                graphRawImage.color = Color.white;
            }
        }

        private void EnsureTextureAllocated()
        {
            if (_graphTexture == null)
            {
                _graphTexture = new Texture2D(TexWidth, TexHeight, TextureFormat.RGBA32, mipChain: false)
                {
                    name = "UI_DynamicSpeedCurveTex",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.DontSave
                };
            }

            if (_pixelBuffer == null || _pixelBuffer.Length != TexWidth * TexHeight)
                _pixelBuffer = new Color32[TexWidth * TexHeight];

            if (_sampledY == null || _sampledY.Length != TexWidth)
                _sampledY = new float[TexWidth];
        }

        private void RenderCurvePixels(SpeedCurveType curve, bool isFlat)
        {
            const int axisLeft = 22;
            const int axisRight = 322;
            const int axisBottom = 16;
            const int axisTop = 132;

            const float curveYLow = 26f;
            const float curveYHigh = 114f;
            int peakDashedY = Mathf.RoundToInt(curveYHigh);

            // Sample exact curve Y across plot columns
            int plotSpanX = axisRight - axisLeft;
            for (int x = 0; x < TexWidth; x++)
            {
                float u = Mathf.Clamp01((x - axisLeft) / (float)plotSpanX);
                float norm = isFlat ? 0.5f : EvaluateNormalized(curve, u);
                _sampledY[x] = Mathf.Lerp(curveYLow, curveYHigh, norm);
            }

            // Clear background transparent (frame card provides dark rounded container)
            var clear = new Color32(0, 0, 0, 0);
            for (int i = 0; i < _pixelBuffer.Length; i++)
                _pixelBuffer[i] = clear;

            // 1) Subtle interior grid lines (6 columns x 4 rows)
            Color gridCol = new Color(1f, 1f, 1f, 0.055f);
            for (int gx = 1; gx <= 6; gx++)
            {
                int px = axisLeft + Mathf.RoundToInt(plotSpanX * (gx / 6f));
                for (int y = axisBottom + 1; y <= peakDashedY; y++)
                    BlendPixel(px, y, gridCol);
            }
            for (int gy = 1; gy <= 3; gy++)
            {
                int py = axisBottom + Mathf.RoundToInt((peakDashedY - axisBottom) * (gy / 4f));
                for (int x = axisLeft + 1; x <= axisRight; x++)
                    BlendPixel(x, py, gridCol);
            }

            // 2) Horizontal dashed peak line at curveYHigh ("140 BPM")
            Color dashCol = new Color(1f, 1f, 1f, 0.24f);
            for (int x = axisLeft + 2; x <= axisRight; x++)
            {
                if (((x - axisLeft) / 5) % 2 == 0)
                    BlendPixel(x, peakDashedY, dashCol);
            }

            // 3) Warm champagne-gold vertical gradient fill underneath the curve
            for (int x = axisLeft + 1; x <= axisRight; x++)
            {
                float cy = _sampledY[x];
                int maxFillY = Mathf.Min(TexHeight - 2, Mathf.CeilToInt(cy));
                for (int y = axisBottom + 1; y <= maxFillY; y++)
                {
                    float edgeCov = Mathf.Clamp01(cy - y + 0.5f);
                    float vFrac = Mathf.Clamp01((y - axisBottom) / Mathf.Max(1f, curveYHigh - axisBottom));
                    float alpha = Mathf.Lerp(0.025f, 0.24f, vFrac) * edgeCov;
                    BlendPixel(x, y, new Color(0.92f, 0.78f, 0.42f, alpha));
                }
            }

            // 4) Axes lines + crisp arrowheads (↑ at top-left, → at bottom-right)
            Color axisCol = new Color(0.78f, 0.78f, 0.82f, 0.42f);
            for (int y = axisBottom; y <= axisTop; y++)
                BlendPixel(axisLeft, y, axisCol);
            for (int x = axisLeft; x <= axisRight + 6; x++)
                BlendPixel(x, axisBottom, axisCol);

            // Top ↑ arrowhead around (axisLeft, axisTop)
            DrawLineSegmentAA(axisLeft, axisTop + 1f, axisLeft - 4.2f, axisTop - 5.2f, 1.25f, axisCol);
            DrawLineSegmentAA(axisLeft, axisTop + 1f, axisLeft + 4.2f, axisTop - 5.2f, 1.25f, axisCol);

            // Right → arrowhead around (axisRight + 6, axisBottom)
            DrawLineSegmentAA(axisRight + 6.5f, axisBottom, axisRight + 0.5f, axisBottom + 4.2f, 1.25f, axisCol);
            DrawLineSegmentAA(axisRight + 6.5f, axisBottom, axisRight + 0.5f, axisBottom - 4.2f, 1.25f, axisCol);

            // 5) Anti-aliased glowing champagne-gold polyline stroke (uniform thickness even on steep staircase risers)
            Color glowCol = new Color(0.94f, 0.78f, 0.36f, 0.26f);
            Color coreCol = new Color(0.97f, 0.87f, 0.56f, 1.00f);
            const int win = 6;

            for (int x = axisLeft; x <= axisRight; x++)
            {
                int x0 = Mathf.Max(axisLeft, x - win);
                int x1 = Mathf.Min(axisRight - 1, x + win);

                float yMinSeg = _sampledY[x];
                float yMaxSeg = _sampledY[x];
                for (int sx = x0; sx <= x1 + 1; sx++)
                {
                    float sy = _sampledY[Mathf.Clamp(sx, axisLeft, axisRight)];
                    if (sy < yMinSeg) yMinSeg = sy;
                    if (sy > yMaxSeg) yMaxSeg = sy;
                }

                int pyStart = Mathf.Max(1, Mathf.FloorToInt(yMinSeg - 5f));
                int pyEnd = Mathf.Min(TexHeight - 2, Mathf.CeilToInt(yMaxSeg + 5f));

                for (int y = pyStart; y <= pyEnd; y++)
                {
                    Vector2 p = new Vector2(x, y);
                    float minDist = 999f;
                    for (int sx = x0; sx <= x1; sx++)
                    {
                        Vector2 a = new Vector2(sx, _sampledY[sx]);
                        Vector2 b = new Vector2(sx + 1, _sampledY[sx + 1]);
                        float d = DistancePointToSegment(p, a, b);
                        if (d < minDist) minDist = d;
                    }

                    // Soft outer glow (radius ~3.8px)
                    if (minDist < 4.0f)
                    {
                        float g = Mathf.Clamp01(1f - (minDist / 4.0f));
                        BlendPixel(x, y, new Color(glowCol.r, glowCol.g, glowCol.b, glowCol.a * g * g));
                    }

                    // Crisp 2.5px core stroke
                    float coreCov = Mathf.Clamp01(1.55f - minDist);
                    if (coreCov > 0.001f)
                        BlendPixel(x, y, new Color(coreCol.r, coreCol.g, coreCol.b, coreCov));
                }
            }

            _graphTexture.SetPixels32(_pixelBuffer);
            _graphTexture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        }

        private void DrawLineSegmentAA(float ax, float ay, float bx, float by, float thickness, Color col)
        {
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ax, bx) - thickness - 2f));
            int x1 = Mathf.Min(TexWidth - 1, Mathf.CeilToInt(Mathf.Max(ax, bx) + thickness + 2f));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ay, by) - thickness - 2f));
            int y1 = Mathf.Min(TexHeight - 1, Mathf.CeilToInt(Mathf.Max(ay, by) + thickness + 2f));
            Vector2 a = new Vector2(ax, ay);
            Vector2 b = new Vector2(bx, by);

            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    float d = DistancePointToSegment(new Vector2(x, y), a, b);
                    float cov = Mathf.Clamp01((thickness * 0.5f + 0.5f) - d);
                    if (cov > 0.001f)
                        BlendPixel(x, y, new Color(col.r, col.g, col.b, col.a * cov));
                }
            }
        }

        private static float DistancePointToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-6f)
                return Vector2.Distance(p, a);
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            return Vector2.Distance(p, a + ab * t);
        }

        private void BlendPixel(int x, int y, Color src)
        {
            if (x < 0 || x >= TexWidth || y < 0 || y >= TexHeight || src.a <= 0.001f)
                return;

            int idx = y * TexWidth + x;
            Color32 dst32 = _pixelBuffer[idx];
            float dstA = dst32.a / 255f;
            float srcA = Mathf.Clamp01(src.a);
            float outA = srcA + dstA * (1f - srcA);
            if (outA <= 1e-5f)
                return;

            float dstR = dst32.r / 255f;
            float dstG = dst32.g / 255f;
            float dstB = dst32.b / 255f;

            float invOutA = 1f / outA;
            float outR = (src.r * srcA + dstR * dstA * (1f - srcA)) * invOutA;
            float outG = (src.g * srcA + dstG * dstA * (1f - srcA)) * invOutA;
            float outB = (src.b * srcA + dstB * dstA * (1f - srcA)) * invOutA;

            _pixelBuffer[idx] = new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(outR * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(outG * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(outB * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(outA * 255f), 0, 255));
        }

#if UNITY_EDITOR
        public void EditorBindReferences(RawImage rawImg, TMP_Text maxLbl, TMP_Text minLbl)
        {
            graphRawImage = rawImg;
            maxBpmLabel = maxLbl;
            minBpmLabel = minLbl;
            RefreshGraph(forceRedraw: true);
        }
#endif
    }
}
