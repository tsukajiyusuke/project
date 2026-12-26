using System;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Stores a baked premultiplied 2D XZ heightfield atlas (RGBAHalf: R=topY*occ, G=botY*occ, B=occ, A=1)
    /// of a supine partner's real skinned mesh surface (abdomen / pelvis / chest / thighs) in Milltina's
    /// baseline local space. Used by GPZ_HeightMapSquish (GPU), SoftBodyBreastController (CPU cushion),
    /// and SelfHandBreastRigController (live finger/palm mirror) so breasts conform strictly to real
    /// partner anatomy and NEVER flatten over empty air space.
    /// </summary>
    [CreateAssetMenu(fileName = "PartnerHeightMapAsset", menuName = "VRGame/SoftBody/Partner HeightMap Asset")]
    public class PartnerHeightMapAsset : ScriptableObject
    {
        public Texture2D heightMapTexture;
        public int tileWidth = 64;
        public int tileHeight = 64;
        public int gridCols = 1;
        public int gridRows = 1;
        public int frameCount = 1;

        [Tooltip("(minX, minZ, sizeX, sizeZ) in Milltina baseline local meters.")]
        public Vector4 boundsXZ = new Vector4(-0.26f, -0.24f, 0.52f, 0.52f);

        [NonSerialized] private float[] _cpuR;
        [NonSerialized] private float[] _cpuG;
        [NonSerialized] private float[] _cpuB;
        [NonSerialized] private int _cpuTexW;
        [NonSerialized] private int _cpuTexH;
        [NonSerialized] private float _cpuMaxTopY = float.MaxValue;

        public bool IsValid => heightMapTexture != null && tileWidth > 0 && tileHeight > 0 && gridCols > 0 && gridRows > 0 && frameCount > 0;
        public float CpuMaxTopY => EnsureCpuCache() ? _cpuMaxTopY : float.MaxValue;

        public void InvalidateCpuCache()
        {
            _cpuR = null;
            _cpuG = null;
            _cpuB = null;
            _cpuTexW = 0;
            _cpuTexH = 0;
            _cpuMaxTopY = float.MaxValue;
        }

        public void WarmupCpuCache()
        {
            EnsureCpuCache();
        }

        private bool EnsureCpuCache()
        {
            if (_cpuR != null) return true;
            if (!IsValid) return false;
            try
            {
                int w = heightMapTexture.width;
                int h = heightMapTexture.height;
                int n = w * h;
                if (n <= 0) return false;
                float[] r = new float[n];
                float[] g = new float[n];
                float[] b = new float[n];
                float maxTopY = float.NegativeInfinity;
                if (heightMapTexture.format == TextureFormat.RGBAHalf && heightMapTexture.isReadable)
                {
                    var raw = heightMapTexture.GetRawTextureData<ushort>();
                    if (raw.Length < n * 4) return false;
                    for (int i = 0, p = 0; i < n; i++, p += 4)
                    {
                        float rv = Mathf.HalfToFloat(raw[p]);
                        float gv = Mathf.HalfToFloat(raw[p + 1]);
                        float bv = Mathf.HalfToFloat(raw[p + 2]);
                        r[i] = rv;
                        g[i] = gv;
                        b[i] = bv;
                        if (bv > 0.05f)
                        {
                            float ty = rv / bv;
                            if (ty > maxTopY) maxTopY = ty;
                        }
                    }
                }
                else
                {
                    Color[] pixels = heightMapTexture.GetPixels(0);
                    if (pixels == null || pixels.Length != n) return false;
                    for (int i = 0; i < n; i++)
                    {
                        Color c = pixels[i];
                        r[i] = c.r;
                        g[i] = c.g;
                        b[i] = c.b;
                        if (c.b > 0.05f)
                        {
                            float ty = c.r / c.b;
                            if (ty > maxTopY) maxTopY = ty;
                        }
                    }
                }
                _cpuR = r;
                _cpuG = g;
                _cpuB = b;
                _cpuTexW = w;
                _cpuTexH = h;
                _cpuMaxTopY = float.IsNegativeInfinity(maxTopY) ? float.NegativeInfinity : (maxTopY + 0.002f);
                return true;
            }
            catch
            {
                _cpuR = null;
                _cpuG = null;
                _cpuB = null;
                return false;
            }
        }

        private Vector3 SampleTileBilinear(float localU, float localV, int frameIdx)
        {
            if (_cpuR == null && !EnsureCpuCache()) return Vector3.zero;
            int maxFi = frameCount > 1 ? frameCount - 1 : 0;
            int fi = frameIdx < 0 ? 0 : (frameIdx > maxFi ? maxFi : frameIdx);
            int col = fi % gridCols;
            int row = fi / gridCols;

            float padU = 0.5f / tileWidth;
            float padV = 0.5f / tileHeight;
            float uvcX = localU < padU ? padU : (localU > 1f - padU ? 1f - padU : localU);
            float uvcY = localV < padV ? padV : (localV > 1f - padV ? 1f - padV : localV);

            float fx = (col + uvcX) * tileWidth - 0.5f;
            float fy = (row + uvcY) * tileHeight - 0.5f;

            int minX = col * tileWidth;
            int maxX = minX + tileWidth - 1;
            int minY = row * tileHeight;
            int maxY = minY + tileHeight - 1;

            int x0 = (int)fx;
            if (fx < x0) x0--;
            if (x0 < minX) x0 = minX;
            else if (x0 > maxX) x0 = maxX;

            int y0 = (int)fy;
            if (fy < y0) y0--;
            if (y0 < minY) y0 = minY;
            else if (y0 > maxY) y0 = maxY;

            int x1 = x0 + 1;
            if (x1 > maxX) x1 = maxX;
            int y1 = y0 + 1;
            if (y1 > maxY) y1 = maxY;

            float tx = fx - x0;
            if (tx < 0f) tx = 0f;
            else if (tx > 1f) tx = 1f;
            float ty = fy - y0;
            if (ty < 0f) ty = 0f;
            else if (ty > 1f) ty = 1f;
            float omtX = 1f - tx;
            float omtY = 1f - ty;

            int row0 = y0 * _cpuTexW;
            int row1 = y1 * _cpuTexW;
            int i00 = row0 + x0;
            int i10 = row0 + x1;
            int i01 = row1 + x0;
            int i11 = row1 + x1;

            float w00 = omtX * omtY;
            float w10 = tx * omtY;
            float w01 = omtX * ty;
            float w11 = tx * ty;

            return new Vector3(
                _cpuR[i00] * w00 + _cpuR[i10] * w10 + _cpuR[i01] * w01 + _cpuR[i11] * w11,
                _cpuG[i00] * w00 + _cpuG[i10] * w10 + _cpuG[i01] * w01 + _cpuG[i11] * w11,
                _cpuB[i00] * w00 + _cpuB[i10] * w10 + _cpuB[i01] * w01 + _cpuB[i11] * w11);
        }

        /// <summary>
        /// Exact CPU mirror of HLSL GPZ_SampleHMap(localUV). Returns premultiplied (topY*occ, botY*occ, occ).
        /// </summary>
        public Vector3 SamplePremultipliedUV(float localU, float localV, int frame0, int frame1, float frameFrac)
        {
            Vector3 s0 = SampleTileBilinear(localU, localV, frame0);
            if (frameFrac > 1e-4f && frame1 != frame0)
            {
                Vector3 s1 = SampleTileBilinear(localU, localV, frame1);
                return Vector3.Lerp(s0, s1, Mathf.Clamp01(frameFrac));
            }
            return s0;
        }

        /// <summary>
        /// Samples partner real top/bottom surface Y and occupancy in Milltina baseline local coordinates.
        /// Returns false if outside bounds or occupancy &lt;= 0.15 (empty air).
        /// </summary>
        public bool TrySampleLocal(
            float localX,
            float localZ,
            int frame0,
            int frame1,
            float frameFrac,
            out float topY,
            out float botY,
            out float occ)
        {
            topY = 0f;
            botY = 0f;
            occ = 0f;
            if (!IsValid || boundsXZ.z <= 1e-5f || boundsXZ.w <= 1e-5f) return false;

            float lu = (localX - boundsXZ.x) / boundsXZ.z;
            float lv = (localZ - boundsXZ.y) / boundsXZ.w;
            if (lu <= 0f || lu >= 1f || lv <= 0f || lv >= 1f) return false;

            Vector3 s = SamplePremultipliedUV(lu, lv, frame0, frame1, frameFrac);
            occ = s.z;
            if (occ <= 0.15f) return false;
            topY = s.x / occ;
            botY = s.y / occ;
            return true;
        }
    }
}
