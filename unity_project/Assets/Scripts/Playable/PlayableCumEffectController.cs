using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using VRGame.SoftBody;
using VRGame.UI;

namespace VRProject.Playable
{
    /// <summary>
    /// OpenXR-native cohesive viscous liquid ejaculation &amp; free arbitrary-surface adhesion controller.
    ///
    /// Execution Order 12680: runs after GPZOpenXRContactBridge (12600), RuntimePlugVisualController (12650),
    /// and PlayableVoiceAndCountdownController (12650) so all Milltina bones, Partner bones, and live bent
    /// plug shaft bones (GST_HBC.001..005) are finalized for the frame.
    ///
    /// Architecture (True Plug-Axis Ballistics + Cohesive Liquid Stream + Arbitrary Live Skinned-Mesh Adhesion):
    ///   1. True Plug-Axis Shooting (ALL Scenes):
    ///        Always fires 3 pulsating cohesive liquid spurts strictly along the live plug tip direction
    ///        (exact bent GST_HBC.003 -> GST_HBC.005 direction when visible) integrated under real gravity.
    ///        Never forces upward +Y overrides on AllFours or any other scene.
    ///   2. Cohesive 3D Tubular Liquid Stream (GPZ_JetStreamMesh + GPZ_ViscousJet_PS):
    ///        Consecutive ballistic stream nodes in each spurt connect into a smooth, continuous 8-sided 3D
    ///        tapered tubular liquid rope with rounded leading head, Plateau-Rayleigh thickness undulation,
    ///        and subtle break-off teardrop slugs — looking like thick cohesive liquid instead of grains.
    ///   3. Unrestricted Live Skinned-Mesh Impact &amp; Curved-Surface Dripping:
    ///        Per-bone bounding-sphere accelerated 4-bone skinned Möller-Trumbore front-face hit detection
    ///        across Milltina Body, Milltina Face, Live Plug (real SMR or analytic capsule fallback), and
    ///        Active Partner Body across all scenes (zero BakeMesh stalls, zero empty-air floating).
    ///        Impacts coalesce into flat-crowned soft-edged merged liquid puddles (GPZ_ViscousBlobs_PS)
    ///        and spawn continuous viscous rivulets that walk exact welded triangle topology with an
    ///        8-slot dynamic bone-locked ParticleSystem.Trails pool.
    ///
    /// Scene Rules:
    ///   - Scene 0 (Kneel), Scene 2 (Lap), Scene 3 (AllFours), Scene 4 (Supine): Fires along live plug axis
    ///     and attaches wherever the ballistic stream physically strikes (Milltina, Live Plug, or Partner).
    ///   - Scene 1 (Nipple): Completely suppressed.
    ///   - Scene Switch: Immediately clears all flying &amp; attached liquid to None.
    ///   - Re-trigger during Stay: Fires a fresh 3-spurt stream that additively pools without erasing existing liquid.
    ///   - Clear (VR Right Stick Click / PC R key): Stops stream immediately and smoothly fades attached liquid over 0.8s -> None.
    /// </summary>
    [DefaultExecutionOrder(12680)]
    public class PlayableCumEffectController : MonoBehaviour
    {
        public enum CumPhase
        {
            None = 0,
            Exec = 1,
            Stay = 2,
            Clear = 3
        }

        public enum SurfaceKind : byte
        {
            MilltinaBody = 0,
            MilltinaFace = 1,
            LivePlug = 2,
            PartnerBody = 3
        }

        private enum BlobKind : byte
        {
            Pool = 0,
            DripHead = 1,
            MicroDrop = 2
        }

        private struct StreamNode
        {
            public bool active;
            public bool hasHit;
            public int chainId;
            public int seqInChain;
            public float age;
            public float hitHoldElapsed;
            public float radius;
            public float pulseStrength;
            public Vector3 spawnPosW;
            public Vector3 posW;
            public Vector3 prevPosW;
            public Vector3 velW;
            public Vector3 hitPosW;
            public bool spawnDripOnHit;
        }

        private struct ViscousBlob
        {
            public bool active;
            public BlobKind kind;
            public SurfaceKind surface;
            public bool isAnalyticPlug;

            // Exact skinned triangle attachment (0.00mm surface floating on any curved body part)
            public int triIdx;
            public float b0;
            public float b1;
            public float b2;

            // Analytic fallback plug capsule attachment (used only when synthetic worldPlugTransform has no visual SMR)
            public float plugPhi;
            public float plugTAlong;

            // World-space tangent flow velocity & viscous physics
            public Vector3 tangentVelW;
            public float age;
            public float bloomDur;
            public float baseWidth;
            public float baseLength;
            public float baseHeight;
            public float skinOffset;
            public float yawOffsetDeg;
            public float viscosityDrag;
            public float gravityScale;
            public float meanderPhase;
            public float meanderFreq;
            public float dripBudgetSec;
            public float travelMeters;
            public float opacityMul;

            // Surface-locked 3D drip rivulet slot index (-1 if none)
            public int rivuletIdx;

            // Cached evaluated world pose for diagnostics & coalescence
            public Vector3 lastWorldPos;
            public Vector3 lastWorldNormal;
        }

        private struct SurfaceHit
        {
            public bool hit;
            public SurfaceKind surface;
            public bool isAnalyticPlug;
            public float dist;
            public Vector3 posW;
            public Vector3 nrmW;
            public int triIdx;
            public float b0;
            public float b1;
            public float b2;
            public float plugPhi;
            public float plugTAlong;
        }

        private struct RivuletAnchor
        {
            public int triIdx;
            public float b0;
            public float b1;
            public float b2;
            public float plugPhi;
            public float plugTAlong;
            public float width;
            public float height;
            public float skinOffset;
        }

        private struct DripRivulet
        {
            public bool active;
            public int ownerBlobIdx;
            public SurfaceKind surface;
            public bool isAnalyticPlug;
            public int anchorCount;
            public float opacityMul;
            public float lastAnchorTravelMeters;
        }

        /// <summary>
        /// Runtime 4-bone exact skinned surface collider &amp; welded-edge triangle walker for any SkinnedMeshRenderer.
        /// Bakes static BlendShapes once at bind time, accelerates raycasts via per-bone bounding spheres,
        /// and skins only touched vertices lazily once per frame (zero BakeMesh stalls, zero GC in StepSimulation).
        /// </summary>
        private sealed class LiveSkinnedSurfaceCollider
        {
            public SkinnedMeshRenderer smr;
            public Mesh sharedMesh;
            public Transform[] bones = Array.Empty<Transform>();
            public Matrix4x4[] bindposes = Array.Empty<Matrix4x4>();
            public Matrix4x4[] skinMatrices = Array.Empty<Matrix4x4>();
            public Vector3[] restVerts = Array.Empty<Vector3>();
            public Vector3[] restNrms = Array.Empty<Vector3>();
            public BoneWeight[] boneWeights = Array.Empty<BoneWeight>();
            public int[] triangles = Array.Empty<int>();
            public int[] triNeighbors = Array.Empty<int>();
            public int[] primaryBonePerVert = Array.Empty<int>();

            // Per-bone CSR triangle index list & 2-level spatial sub-cluster bounding spheres (32 tris/cluster)
            private const int ClusterTriSize = 32;
            public int[] boneTriStart = Array.Empty<int>();
            public int[] boneTriIndices = Array.Empty<int>();
            public Vector3[] boneLocalSphereCenter = Array.Empty<Vector3>();
            public float[] boneLocalSphereRadius = Array.Empty<float>();
            public Vector3[] boneWorldSphereCenter = Array.Empty<Vector3>();
            public float[] boneWorldSphereRadius = Array.Empty<float>();
            public bool[] boneHasTris = Array.Empty<bool>();
            public int[] boneClusterStart = Array.Empty<int>();
            public int[] clusterTriStart = Array.Empty<int>();
            public Vector3[] clusterLocalCenter = Array.Empty<Vector3>();
            public float[] clusterLocalRadius = Array.Empty<float>();
            public Matrix4x4[] boneLocalToWorld = Array.Empty<Matrix4x4>();
            public Matrix4x4[] boneWorldToLocal = Array.Empty<Matrix4x4>();
            public float[] boneInvScale = Array.Empty<float>();
            public int[] boneInvStamp = Array.Empty<int>();
            public float frameSpherePad = 0.035f;

            // Lazy per-frame vertex skinning cache
            public int skinFrameId;
            public int[] vertFrameStamp = Array.Empty<int>();
            public Vector3[] skinnedVerts = Array.Empty<Vector3>();
            public Vector3[] skinnedNrms = Array.Empty<Vector3>();

            // Per-vertex GPZ shader mask cache: x = _GPZ_Mask.r, y = _GPZ_Mask.b (RealDent), z = _GPZ_TouchMask.r
            public Vector3[] gpzMaskRBT = Array.Empty<Vector3>();
            public bool hasGpzMask;
            private GPZOpenXRContactBridge _activeGpzDeformer;

            public Vector3 meshWorldCenter;
            public float meshWorldRadius;
            public bool isBound;
            public bool isRigidNoBones;
            public int triCount;
            public int vertCount;
            public int lastBlendShapeHash;

            public bool IsVisibleAndActive =>
                isBound && smr != null && smr.enabled && smr.gameObject.activeInHierarchy;

            public bool HasActiveGpzDeformer => _activeGpzDeformer != null && hasGpzMask;

            public void Clear()
            {
                smr = null;
                sharedMesh = null;
                isBound = false;
                hasGpzMask = false;
                _activeGpzDeformer = null;
                triCount = 0;
                vertCount = 0;
            }

            public bool Bind(SkinnedMeshRenderer targetSmr, bool forceRebuildTopology = false, bool trackBlendShapeChanges = true)
            {
                if (targetSmr == null || targetSmr.sharedMesh == null)
                {
                    Clear();
                    return false;
                }

                Mesh mesh = targetSmr.sharedMesh;
#if !UNITY_EDITOR
                if (!mesh.isReadable)
                {
                    Clear();
                    return false;
                }
#endif

                bool sameMesh = isBound && sharedMesh == mesh && !forceRebuildTopology;
                int bsHash = (trackBlendShapeChanges && mesh.blendShapeCount > 0)
                    ? ComputeBlendShapeWeightsHash(targetSmr, mesh)
                    : 0;

                // Fast zero-alloc rebind path: same sharedMesh and unchanged BlendShapes -> just refresh SMR & bone Transform refs (~0.01ms!)
                if (sameMesh && (!trackBlendShapeChanges || bsHash == lastBlendShapeHash))
                {
                    smr = targetSmr;
                    bones = targetSmr.bones ?? Array.Empty<Transform>();
                    int bLenFast = isRigidNoBones ? 1 : bones.Length;
                    if (skinMatrices.Length != bLenFast) skinMatrices = new Matrix4x4[bLenFast];
                    if (boneLocalToWorld.Length != bLenFast) boneLocalToWorld = new Matrix4x4[bLenFast];
                    if (boneWorldToLocal.Length != bLenFast) boneWorldToLocal = new Matrix4x4[bLenFast];
                    if (boneInvScale.Length != bLenFast) boneInvScale = new float[bLenFast];
                    if (boneInvStamp.Length != bLenFast) boneInvStamp = new int[bLenFast];
                    skinFrameId = 0;
                    Array.Clear(vertFrameStamp, 0, vertFrameStamp.Length);
                    Array.Clear(boneInvStamp, 0, boneInvStamp.Length);
                    return true;
                }

                smr = targetSmr;
                sharedMesh = mesh;
                lastBlendShapeHash = bsHash;

                Vector3[] baseVerts = mesh.vertices;
                Vector3[] baseNrms = mesh.normals;
                int vCount = baseVerts != null ? baseVerts.Length : 0;
                int[] tris = mesh.triangles;
                int tCount = tris != null ? tris.Length / 3 : 0;
                if (vCount == 0 || tCount == 0)
                {
                    Clear();
                    return false;
                }

                vertCount = vCount;
                triCount = tCount;

                if (restVerts.Length != vCount) restVerts = new Vector3[vCount];
                if (restNrms.Length != vCount) restNrms = new Vector3[vCount];
                Array.Copy(baseVerts, restVerts, vCount);
                if (baseNrms != null && baseNrms.Length == vCount)
                    Array.Copy(baseNrms, restNrms, vCount);
                else
                    for (int i = 0; i < vCount; i++) restNrms[i] = Vector3.up;

                // Bake active BlendShapes (body variants Big100/Cow100/PlusXL, face jaw/cheeks, etc.)
                int bsCount = mesh.blendShapeCount;
                if (bsCount > 0)
                {
                    Vector3[] dv = null;
                    Vector3[] dn = null;
                    Vector3[] dt = null;
                    for (int s = 0; s < bsCount; s++)
                    {
                        float w = targetSmr.GetBlendShapeWeight(s);
                        if (Mathf.Abs(w) < 0.01f) continue;
                        int fc = mesh.GetBlendShapeFrameCount(s);
                        if (fc <= 0) continue;
                        int lastFrame = fc - 1;
                        float frameW = mesh.GetBlendShapeFrameWeight(s, lastFrame);
                        if (Mathf.Abs(frameW) < 1e-4f) continue;
                        float ratio = w / frameW;

                        if (dv == null)
                        {
                            dv = new Vector3[vCount];
                            dn = new Vector3[vCount];
                            dt = new Vector3[vCount];
                        }
                        mesh.GetBlendShapeFrameVertices(s, lastFrame, dv, dn, dt);
                        for (int i = 0; i < vCount; i++)
                        {
                            restVerts[i] += dv[i] * ratio;
                            restNrms[i] += dn[i] * ratio;
                        }
                    }
                    for (int i = 0; i < vCount; i++)
                    {
                        if (restNrms[i].sqrMagnitude > 1e-8f) restNrms[i].Normalize();
                        else restNrms[i] = Vector3.up;
                    }
                }

                bones = targetSmr.bones ?? Array.Empty<Transform>();
                bindposes = mesh.bindposes ?? Array.Empty<Matrix4x4>();
                boneWeights = mesh.boneWeights ?? Array.Empty<BoneWeight>();
                isRigidNoBones = bones.Length == 0 || bindposes.Length != bones.Length || boneWeights.Length != vCount;

                int bCount = isRigidNoBones ? 1 : bones.Length;
                if (skinMatrices.Length != bCount) skinMatrices = new Matrix4x4[bCount];
                if (vertFrameStamp.Length != vCount) vertFrameStamp = new int[vCount];
                if (skinnedVerts.Length != vCount) skinnedVerts = new Vector3[vCount];
                if (skinnedNrms.Length != vCount) skinnedNrms = new Vector3[vCount];
                skinFrameId = 0;
                Array.Clear(vertFrameStamp, 0, vCount);

                if (!sameMesh)
                {
                    triangles = tris;
                    BuildWeldedTriNeighbors();
                }

                if (primaryBonePerVert.Length != vCount) primaryBonePerVert = new int[vCount];
                for (int i = 0; i < vCount; i++)
                {
                    if (isRigidNoBones)
                    {
                        primaryBonePerVert[i] = 0;
                    }
                    else
                    {
                        int bi = boneWeights[i].boneIndex0;
                        primaryBonePerVert[i] = (bi >= 0 && bi < bCount) ? bi : 0;
                    }
                }

                BuildPerBoneTriangleSpheres(bCount);
                if (!sameMesh || !hasGpzMask)
                    CacheGpzMasksFromMaterials(targetSmr, mesh);
                isBound = true;
                return true;
            }

            private static int ComputeBlendShapeWeightsHash(SkinnedMeshRenderer targetSmr, Mesh mesh)
            {
                unchecked
                {
                    int hash = 17;
                    int bsCount = mesh.blendShapeCount;
                    for (int s = 0; s < bsCount; s++)
                    {
                        float w = targetSmr.GetBlendShapeWeight(s);
                        if (Mathf.Abs(w) < 0.01f) continue;
                        hash = hash * 31 + s;
                        hash = hash * 31 + Mathf.RoundToInt(w * 100f);
                    }
                    return hash;
                }
            }

            private void CacheGpzMasksFromMaterials(SkinnedMeshRenderer targetSmr, Mesh mesh)
            {
                hasGpzMask = false;
                if (targetSmr == null || mesh == null || vertCount <= 0)
                    return;

                Material[] mats = targetSmr.sharedMaterials;
                if (mats == null || mats.Length == 0)
                    return;

                Vector2[] uvs = mesh.uv;
                if (uvs == null || uvs.Length != vertCount)
                    return;

                bool anyGpzMat = false;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || mat.shader == null) continue;
                    if (mat.shader.name.IndexOf("GPZ", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        (mat.HasProperty("_GPZ_Mask") || mat.HasProperty("_GPZ_TouchMask")))
                    {
                        anyGpzMat = true;
                        break;
                    }
                }
                if (!anyGpzMat)
                    return;

                if (gpzMaskRBT.Length != vertCount)
                    gpzMaskRBT = new Vector3[vertCount];
                Array.Clear(gpzMaskRBT, 0, vertCount);

                var readableCache = new Dictionary<Texture, Texture2D>(4);
                var tempTextures = new List<Texture2D>(4);
                bool anyNonZero = false;

                try
                {
                    Texture2D GetReadableTex(Texture src)
                    {
                        if (src == null) return null;
                        if (readableCache.TryGetValue(src, out Texture2D cached))
                            return cached;

                        if (src is Texture2D t2d && t2d.isReadable)
                        {
                            readableCache[src] = t2d;
                            return t2d;
                        }

                        // One-time GPU blit fallback when texture is not marked isReadable (e.g., third-party mask assets)
                        int rw = Mathf.Clamp(src.width, 4, 512);
                        int rh = Mathf.Clamp(src.height, 4, 512);
                        RenderTexture rt = RenderTexture.GetTemporary(rw, rh, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                        RenderTexture prev = RenderTexture.active;
                        try
                        {
                            Graphics.Blit(src, rt);
                            RenderTexture.active = rt;
                            var copy = new Texture2D(rw, rh, TextureFormat.RGBA32, false, true);
                            copy.ReadPixels(new Rect(0, 0, rw, rh), 0, 0);
                            copy.Apply(false, false);
                            readableCache[src] = copy;
                            tempTextures.Add(copy);
                            return copy;
                        }
                        finally
                        {
                            RenderTexture.active = prev;
                            RenderTexture.ReleaseTemporary(rt);
                        }
                    }

                    int subCount = Mathf.Min(mesh.subMeshCount, mats.Length);
                    bool[] sampledVert = new bool[vertCount];

                    for (int sm = 0; sm < subCount; sm++)
                    {
                        Material mat = mats[sm];
                        if (mat == null || mat.shader == null) continue;
                        if (mat.shader.name.IndexOf("GPZ", StringComparison.OrdinalIgnoreCase) < 0) continue;

                        Texture maskSrc = mat.HasProperty("_GPZ_Mask") ? mat.GetTexture("_GPZ_Mask") : null;
                        Texture touchSrc = mat.HasProperty("_GPZ_TouchMask") ? mat.GetTexture("_GPZ_TouchMask") : null;
                        Texture2D maskTex = GetReadableTex(maskSrc);
                        Texture2D touchTex = GetReadableTex(touchSrc);
                        if (maskTex == null && touchTex == null) continue;

                        bool sameTex = maskTex != null && maskTex == touchTex;
                        int[] subTris = mesh.GetTriangles(sm);
                        for (int k = 0; k < subTris.Length; k++)
                        {
                            int vi = subTris[k];
                            if (vi < 0 || vi >= vertCount || sampledVert[vi]) continue;
                            sampledVert[vi] = true;

                            Vector2 uv = uvs[vi];
                            float u = Mathf.Repeat(uv.x, 1f);
                            float v = Mathf.Repeat(uv.y, 1f);

                            float mr = 0f, mb = 0f, tr = 0f;
                            if (maskTex != null)
                            {
                                Color c = maskTex.GetPixelBilinear(u, v);
                                mr = c.r;
                                mb = c.b;
                                if (sameTex) tr = c.r;
                            }
                            if (!sameTex && touchTex != null)
                            {
                                tr = touchTex.GetPixelBilinear(u, v).r;
                            }

                            if (mr > 0.001f || mb > 0.001f || tr > 0.001f)
                            {
                                gpzMaskRBT[vi] = new Vector3(mr, mb, tr);
                                anyNonZero = true;
                            }
                        }
                    }
                }
                finally
                {
                    for (int i = 0; i < tempTextures.Count; i++)
                    {
                        if (tempTextures[i] != null)
                        {
                            if (Application.isPlaying) UnityEngine.Object.Destroy(tempTextures[i]);
                            else UnityEngine.Object.DestroyImmediate(tempTextures[i]);
                        }
                    }
                }

                hasGpzMask = anyNonZero;
            }

            private void BuildWeldedTriNeighbors()
            {
                triNeighbors = new int[triCount * 3];
                for (int i = 0; i < triNeighbors.Length; i++) triNeighbors[i] = -1;

                // Weld vertices across UV seams (0.1mm grid) so viscous drips cross chest/face UV seams smoothly!
                var posToWeld = new Dictionary<long, int>(vertCount);
                int[] weldedId = new int[vertCount];
                int nextWeld = 0;
                for (int i = 0; i < vertCount; i++)
                {
                    Vector3 p = restVerts[i];
                    long qx = Mathf.RoundToInt(p.x * 10000f) + 500000L;
                    long qy = Mathf.RoundToInt(p.y * 10000f) + 500000L;
                    long qz = Mathf.RoundToInt(p.z * 10000f) + 500000L;
                    long key = (qx << 40) ^ (qy << 20) ^ qz;
                    if (!posToWeld.TryGetValue(key, out int wid))
                    {
                        wid = nextWeld++;
                        posToWeld[key] = wid;
                    }
                    weldedId[i] = wid;
                }

                var edgeMap = new Dictionary<long, int>(triCount * 2);
                for (int t = 0; t < triCount; t++)
                {
                    int w0 = weldedId[triangles[t * 3]];
                    int w1 = weldedId[triangles[t * 3 + 1]];
                    int w2 = weldedId[triangles[t * 3 + 2]];

                    // Edge 0 = (w1, w2) opposite v0; Edge 1 = (w2, w0) opposite v1; Edge 2 = (w0, w1) opposite v2
                    LinkEdge(edgeMap, t, 0, w1, w2);
                    LinkEdge(edgeMap, t, 1, w2, w0);
                    LinkEdge(edgeMap, t, 2, w0, w1);
                }
            }

            private void LinkEdge(Dictionary<long, int> edgeMap, int tri, int edgeIdx, int a, int b)
            {
                if (a == b) return;
                int lo = a < b ? a : b;
                int hi = a < b ? b : a;
                long key = ((long)lo << 32) | (uint)hi;
                int encoded = (tri << 2) | edgeIdx;
                if (edgeMap.TryGetValue(key, out int otherEnc))
                {
                    int otherTri = otherEnc >> 2;
                    int otherEdge = otherEnc & 3;
                    if (otherTri != tri)
                    {
                        triNeighbors[tri * 3 + edgeIdx] = otherTri;
                        triNeighbors[otherTri * 3 + otherEdge] = tri;
                    }
                }
                else
                {
                    edgeMap[key] = encoded;
                }
            }

            private void BuildPerBoneTriangleSpheres(int bCount)
            {
                if (boneTriStart.Length != bCount + 1) boneTriStart = new int[bCount + 1];
                if (boneTriIndices.Length != triCount) boneTriIndices = new int[triCount];
                if (boneLocalSphereCenter.Length != bCount) boneLocalSphereCenter = new Vector3[bCount];
                if (boneLocalSphereRadius.Length != bCount) boneLocalSphereRadius = new float[bCount];
                if (boneWorldSphereCenter.Length != bCount) boneWorldSphereCenter = new Vector3[bCount];
                if (boneWorldSphereRadius.Length != bCount) boneWorldSphereRadius = new float[bCount];
                if (boneHasTris.Length != bCount) boneHasTris = new bool[bCount];
                if (boneClusterStart.Length != bCount + 1) boneClusterStart = new int[bCount + 1];
                if (boneLocalToWorld.Length != bCount) boneLocalToWorld = new Matrix4x4[bCount];
                if (boneWorldToLocal.Length != bCount) boneWorldToLocal = new Matrix4x4[bCount];
                if (boneInvScale.Length != bCount) boneInvScale = new float[bCount];
                if (boneInvStamp.Length != bCount) boneInvStamp = new int[bCount];
                Array.Clear(boneInvStamp, 0, boneInvStamp.Length);

                int[] counts = new int[bCount];
                for (int t = 0; t < triCount; t++)
                {
                    int b = primaryBonePerVert[triangles[t * 3]];
                    counts[b]++;
                }

                int running = 0;
                int totalClusters = 0;
                for (int b = 0; b < bCount; b++)
                {
                    boneTriStart[b] = running;
                    boneClusterStart[b] = totalClusters;
                    boneHasTris[b] = counts[b] > 0;
                    if (counts[b] > 0)
                        totalClusters += (counts[b] + ClusterTriSize - 1) / ClusterTriSize;
                    running += counts[b];
                    counts[b] = boneTriStart[b];
                }
                boneTriStart[bCount] = running;
                boneClusterStart[bCount] = totalClusters;

                for (int t = 0; t < triCount; t++)
                {
                    int b = primaryBonePerVert[triangles[t * 3]];
                    boneTriIndices[counts[b]++] = t;
                }

                if (clusterTriStart.Length != totalClusters + 1) clusterTriStart = new int[totalClusters + 1];
                if (clusterLocalCenter.Length != totalClusters) clusterLocalCenter = new Vector3[totalClusters];
                if (clusterLocalRadius.Length != totalClusters) clusterLocalRadius = new float[totalClusters];

                uint[] mortonKeys = null;
                int[] triScratch = null;
                int clusterIdx = 0;

                for (int b = 0; b < bCount; b++)
                {
                    if (!boneHasTris[b])
                    {
                        boneLocalSphereCenter[b] = Vector3.zero;
                        boneLocalSphereRadius[b] = 0f;
                        continue;
                    }

                    Matrix4x4 toBoneLocal = isRigidNoBones ? Matrix4x4.identity : bindposes[b];
                    Vector3 minL = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                    Vector3 maxL = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                    int start = boneTriStart[b];
                    int end = boneTriStart[b + 1];
                    int len = end - start;
                    for (int k = start; k < end; k++)
                    {
                        int t = boneTriIndices[k];
                        for (int c = 0; c < 3; c++)
                        {
                            Vector3 lp = toBoneLocal.MultiplyPoint3x4(restVerts[triangles[t * 3 + c]]);
                            if (lp.x < minL.x) minL.x = lp.x;
                            if (lp.y < minL.y) minL.y = lp.y;
                            if (lp.z < minL.z) minL.z = lp.z;
                            if (lp.x > maxL.x) maxL.x = lp.x;
                            if (lp.y > maxL.y) maxL.y = lp.y;
                            if (lp.z > maxL.z) maxL.z = lp.z;
                        }
                    }

                    Vector3 centerL = 0.5f * (minL + maxL);
                    float maxR2 = 0f;
                    for (int k = start; k < end; k++)
                    {
                        int t = boneTriIndices[k];
                        for (int c = 0; c < 3; c++)
                        {
                            Vector3 lp = toBoneLocal.MultiplyPoint3x4(restVerts[triangles[t * 3 + c]]);
                            float d2 = (lp - centerL).sqrMagnitude;
                            if (d2 > maxR2) maxR2 = d2;
                        }
                    }
                    boneLocalSphereCenter[b] = centerL;
                    boneLocalSphereRadius[b] = Mathf.Sqrt(maxR2);

                    // Spatially sort triangles inside this bone by 3D 10-bit Morton code so 32-tri sub-clusters are ultra-tight (~2-3cm radius!)
                    if (len > ClusterTriSize)
                    {
                        if (mortonKeys == null || mortonKeys.Length < len)
                        {
                            mortonKeys = new uint[len];
                            triScratch = new int[len];
                        }
                        Vector3 span = maxL - minL;
                        float invX = span.x > 1e-6f ? (1023f / span.x) : 0f;
                        float invY = span.y > 1e-6f ? (1023f / span.y) : 0f;
                        float invZ = span.z > 1e-6f ? (1023f / span.z) : 0f;
                        for (int i = 0; i < len; i++)
                        {
                            int t = boneTriIndices[start + i];
                            int ti = t * 3;
                            Vector3 c0 = toBoneLocal.MultiplyPoint3x4(restVerts[triangles[ti]]);
                            Vector3 c1 = toBoneLocal.MultiplyPoint3x4(restVerts[triangles[ti + 1]]);
                            Vector3 c2 = toBoneLocal.MultiplyPoint3x4(restVerts[triangles[ti + 2]]);
                            Vector3 cent = (c0 + c1 + c2) * (1f / 3f);
                            uint qx = (uint)Mathf.Clamp((int)((cent.x - minL.x) * invX), 0, 1023);
                            uint qy = (uint)Mathf.Clamp((int)((cent.y - minL.y) * invY), 0, 1023);
                            uint qz = (uint)Mathf.Clamp((int)((cent.z - minL.z) * invZ), 0, 1023);
                            mortonKeys[i] = ExpandBits10(qx) | (ExpandBits10(qy) << 1) | (ExpandBits10(qz) << 2);
                            triScratch[i] = t;
                        }
                        Array.Sort(mortonKeys, triScratch, 0, len);
                        Array.Copy(triScratch, 0, boneTriIndices, start, len);
                    }

                    // Build tight local bounding sphere per 32-triangle cluster
                    for (int k0 = start; k0 < end; k0 += ClusterTriSize)
                    {
                        int k1 = k0 + ClusterTriSize < end ? k0 + ClusterTriSize : end;
                        clusterTriStart[clusterIdx] = k0;

                        Vector3 cMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                        Vector3 cMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                        for (int k = k0; k < k1; k++)
                        {
                            int ti = boneTriIndices[k] * 3;
                            for (int c = 0; c < 3; c++)
                            {
                                Vector3 lp = toBoneLocal.MultiplyPoint3x4(restVerts[triangles[ti + c]]);
                                if (lp.x < cMin.x) cMin.x = lp.x;
                                if (lp.y < cMin.y) cMin.y = lp.y;
                                if (lp.z < cMin.z) cMin.z = lp.z;
                                if (lp.x > cMax.x) cMax.x = lp.x;
                                if (lp.y > cMax.y) cMax.y = lp.y;
                                if (lp.z > cMax.z) cMax.z = lp.z;
                            }
                        }
                        Vector3 cCent = 0.5f * (cMin + cMax);
                        float cMaxR2 = 0f;
                        for (int k = k0; k < k1; k++)
                        {
                            int ti = boneTriIndices[k] * 3;
                            for (int c = 0; c < 3; c++)
                            {
                                Vector3 lp = toBoneLocal.MultiplyPoint3x4(restVerts[triangles[ti + c]]);
                                float d2 = (lp - cCent).sqrMagnitude;
                                if (d2 > cMaxR2) cMaxR2 = d2;
                            }
                        }
                        clusterLocalCenter[clusterIdx] = cCent;
                        clusterLocalRadius[clusterIdx] = Mathf.Sqrt(cMaxR2);
                        clusterIdx++;
                    }
                }
                clusterTriStart[totalClusters] = running;
            }

            private static uint ExpandBits10(uint v)
            {
                v = (v | (v << 16)) & 0x030000FFu;
                v = (v | (v << 8)) & 0x0300F00Fu;
                v = (v | (v << 4)) & 0x030C30C3u;
                v = (v | (v << 2)) & 0x09249249u;
                return v;
            }

            public void BeginFrame(bool updateCollisionSpheres, GPZOpenXRContactBridge gpzDeformer = null)
            {
                if (!IsVisibleAndActive)
                {
                    _activeGpzDeformer = null;
                    return;
                }

                _activeGpzDeformer = (hasGpzMask && gpzDeformer != null && gpzDeformer.HasActiveBodyDeformation)
                    ? gpzDeformer
                    : null;

                skinFrameId++;
                if (skinFrameId <= 0)
                {
                    skinFrameId = 1;
                    Array.Clear(vertFrameStamp, 0, vertFrameStamp.Length);
                    Array.Clear(boneInvStamp, 0, boneInvStamp.Length);
                }

                float spherePad = _activeGpzDeformer != null ? 0.055f : 0.035f;
                frameSpherePad = spherePad;

                if (isRigidNoBones)
                {
                    Matrix4x4 l2w = smr.transform.localToWorldMatrix;
                    skinMatrices[0] = l2w;
                    boneLocalToWorld[0] = l2w;
                    if (updateCollisionSpheres && boneHasTris[0])
                    {
                        Vector3 cw = l2w.MultiplyPoint3x4(boneLocalSphereCenter[0]);
                        float maxScale = MaxAxisScale(in l2w);
                        float rw = boneLocalSphereRadius[0] * maxScale + spherePad;
                        boneWorldSphereCenter[0] = cw;
                        boneWorldSphereRadius[0] = rw;
                        meshWorldCenter = cw;
                        meshWorldRadius = rw;
                    }
                    return;
                }

                int bCount = bones.Length;
                Vector3 bbMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 bbMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                bool hasAnySphere = false;

                for (int b = 0; b < bCount; b++)
                {
                    Transform bt = bones[b];
                    Matrix4x4 l2w = bt != null ? bt.localToWorldMatrix : smr.transform.localToWorldMatrix;
                    skinMatrices[b] = l2w * bindposes[b];
                    boneLocalToWorld[b] = l2w;

                    if (updateCollisionSpheres && boneHasTris[b])
                    {
                        Vector3 cw = l2w.MultiplyPoint3x4(boneLocalSphereCenter[b]);
                        float rw = boneLocalSphereRadius[b] * MaxAxisScale(in l2w) + spherePad;
                        boneWorldSphereCenter[b] = cw;
                        boneWorldSphereRadius[b] = rw;

                        Vector3 ext = new Vector3(rw, rw, rw);
                        Vector3 mn = cw - ext;
                        Vector3 mx = cw + ext;
                        if (mn.x < bbMin.x) bbMin.x = mn.x;
                        if (mn.y < bbMin.y) bbMin.y = mn.y;
                        if (mn.z < bbMin.z) bbMin.z = mn.z;
                        if (mx.x > bbMax.x) bbMax.x = mx.x;
                        if (mx.y > bbMax.y) bbMax.y = mx.y;
                        if (mx.z > bbMax.z) bbMax.z = mx.z;
                        hasAnySphere = true;
                    }
                }

                if (updateCollisionSpheres)
                {
                    if (hasAnySphere)
                    {
                        meshWorldCenter = 0.5f * (bbMin + bbMax);
                        meshWorldRadius = 0.5f * (bbMax - bbMin).magnitude;
                    }
                    else
                    {
                        meshWorldCenter = smr.transform.position;
                        meshWorldRadius = 0f;
                    }
                }
            }

            private static float MaxAxisScale(in Matrix4x4 m)
            {
                float sx2 = m.m00 * m.m00 + m.m10 * m.m10 + m.m20 * m.m20;
                float sy2 = m.m01 * m.m01 + m.m11 * m.m11 + m.m21 * m.m21;
                float sz2 = m.m02 * m.m02 + m.m12 * m.m12 + m.m22 * m.m22;
                float max2 = sx2 > sy2 ? (sx2 > sz2 ? sx2 : sz2) : (sy2 > sz2 ? sy2 : sz2);
                return Mathf.Sqrt(Mathf.Max(1e-8f, max2));
            }

            public void GetSkinnedVertex(int v, out Vector3 pW, out Vector3 nW)
            {
                if (vertFrameStamp[v] == skinFrameId)
                {
                    pW = skinnedVerts[v];
                    nW = skinnedNrms[v];
                    return;
                }

                Vector3 rv = restVerts[v];
                Vector3 rn = restNrms[v];
                if (isRigidNoBones)
                {
                    Matrix4x4 m = skinMatrices[0];
                    pW = m.MultiplyPoint3x4(rv);
                    Vector3 nr = m.MultiplyVector(rn);
                    nW = nr.sqrMagnitude > 1e-8f ? nr.normalized : Vector3.up;
                }
                else
                {
                    BoneWeight bw = boneWeights[v];
                    Vector3 p = Vector3.zero;
                    Vector3 nr = Vector3.zero;
                    int bLen = skinMatrices.Length;
                    if (bw.weight0 > 1e-4f && bw.boneIndex0 >= 0 && bw.boneIndex0 < bLen)
                    {
                        Matrix4x4 m = skinMatrices[bw.boneIndex0];
                        p += m.MultiplyPoint3x4(rv) * bw.weight0;
                        nr += m.MultiplyVector(rn) * bw.weight0;
                    }
                    if (bw.weight1 > 1e-4f && bw.boneIndex1 >= 0 && bw.boneIndex1 < bLen)
                    {
                        Matrix4x4 m = skinMatrices[bw.boneIndex1];
                        p += m.MultiplyPoint3x4(rv) * bw.weight1;
                        nr += m.MultiplyVector(rn) * bw.weight1;
                    }
                    if (bw.weight2 > 1e-4f && bw.boneIndex2 >= 0 && bw.boneIndex2 < bLen)
                    {
                        Matrix4x4 m = skinMatrices[bw.boneIndex2];
                        p += m.MultiplyPoint3x4(rv) * bw.weight2;
                        nr += m.MultiplyVector(rn) * bw.weight2;
                    }
                    if (bw.weight3 > 1e-4f && bw.boneIndex3 >= 0 && bw.boneIndex3 < bLen)
                    {
                        Matrix4x4 m = skinMatrices[bw.boneIndex3];
                        p += m.MultiplyPoint3x4(rv) * bw.weight3;
                        nr += m.MultiplyVector(rn) * bw.weight3;
                    }
                    pW = p;
                    nW = nr.sqrMagnitude > 1e-8f ? nr.normalized : Vector3.up;
                }

                if (_activeGpzDeformer != null && hasGpzMask)
                {
                    Vector3 mk = gpzMaskRBT[v];
                    if (mk.x > 0.001f || mk.y > 0.001f || mk.z > 0.001f)
                        _activeGpzDeformer.EvaluateBodyVertexDeformationWorld(ref pW, ref nW, mk.x, mk.y, mk.z);
                }

                skinnedVerts[v] = pW;
                skinnedNrms[v] = nW;
                vertFrameStamp[v] = skinFrameId;
            }

            public bool EvaluateTriangle(int triIdx, float b0, float b1, float b2, out Vector3 posW, out Vector3 nrmW)
            {
                if (!IsVisibleAndActive || triIdx < 0 || triIdx >= triCount)
                {
                    posW = Vector3.zero;
                    nrmW = Vector3.up;
                    return false;
                }

                int baseI = triIdx * 3;
                GetSkinnedVertex(triangles[baseI], out Vector3 p0, out Vector3 n0);
                GetSkinnedVertex(triangles[baseI + 1], out Vector3 p1, out Vector3 n1);
                GetSkinnedVertex(triangles[baseI + 2], out Vector3 p2, out Vector3 n2);

                posW = p0 * b0 + p1 * b1 + p2 * b2;
                Vector3 nMix = n0 * b0 + n1 * b1 + n2 * b2;
                if (nMix.sqrMagnitude < 1e-8f)
                {
                    nMix = Vector3.Cross(p1 - p0, p2 - p0);
                }
                nrmW = nMix.sqrMagnitude > 1e-8f ? nMix.normalized : Vector3.up;
                return true;
            }

            public Transform GetDominantBone(int triIdx, float b0, float b1, float b2)
            {
                if (!isBound || triIdx < 0 || triIdx >= triCount)
                    return smr != null ? smr.transform : null;
                if (isRigidNoBones)
                    return smr != null ? smr.transform : null;

                int baseI = triIdx * 3;
                int vIdx = (b0 >= b1 && b0 >= b2) ? triangles[baseI] : (b1 >= b2 ? triangles[baseI + 1] : triangles[baseI + 2]);
                int bi = primaryBonePerVert[vIdx];
                if (bi >= 0 && bi < bones.Length && bones[bi] != null)
                    return bones[bi];
                return smr != null ? smr.transform : null;
            }

            public bool RaycastSegment(
                Vector3 segStart,
                Vector3 segEnd,
                float maxDist,
                SurfaceKind surfaceKind,
                ref SurfaceHit bestHit)
            {
                return RaycastSegment(segStart, segEnd, maxDist, surfaceKind, ref bestHit, checkBackfaceEscape: false, out _);
            }

            public bool RaycastSegment(
                Vector3 segStart,
                Vector3 segEnd,
                float maxDist,
                SurfaceKind surfaceKind,
                ref SurfaceHit bestHit,
                bool checkBackfaceEscape,
                out bool hitBackfaceCloser)
            {
                hitBackfaceCloser = false;
                if (!IsVisibleAndActive)
                    return false;

                Vector3 segVec = segEnd - segStart;
                float segLen = segVec.magnitude;
                if (segLen < 1e-6f)
                    return false;
                Vector3 segDir = segVec / segLen;
                float searchLimit = Mathf.Min(maxDist, segLen + 0.002f);

                // Quick whole-mesh sphere reject
                float rMesh = meshWorldRadius + 0.006f;
                if (DistancePointToSegmentSq(meshWorldCenter, segStart, segEnd) > rMesh * rMesh)
                    return false;

                bool hitAny = false;
                float nearestBackfaceDist = float.MaxValue;
                int bCount = boneHasTris.Length;
                for (int b = 0; b < bCount; b++)
                {
                    if (!boneHasTris[b]) continue;
                    float rb = boneWorldSphereRadius[b] + 0.006f;
                    if (DistancePointToSegmentSq(boneWorldSphereCenter[b], segStart, segEnd) > rb * rb)
                        continue;

                    // Lazily invert this bone's L2W once per frame so 32-tri sub-clusters cull 95-98% of distant triangles BEFORE skinning & GPZ!
                    if (boneInvStamp[b] != skinFrameId)
                    {
                        Matrix4x4 invM = boneLocalToWorld[b].inverse;
                        boneWorldToLocal[b] = invM;
                        boneInvScale[b] = MaxAxisScale(in invM);
                        boneInvStamp[b] = skinFrameId;
                    }
                    Matrix4x4 w2l = boneWorldToLocal[b];
                    Vector3 segStartL = w2l.MultiplyPoint3x4(segStart);
                    Vector3 segEndL = w2l.MultiplyPoint3x4(segEnd);
                    float localPad = (frameSpherePad + 0.006f) * boneInvScale[b];

                    int cStart = boneClusterStart[b];
                    int cEnd = boneClusterStart[b + 1];
                    for (int cl = cStart; cl < cEnd; cl++)
                    {
                        float rc = clusterLocalRadius[cl] + localPad;
                        if (DistancePointToSegmentSq(clusterLocalCenter[cl], segStartL, segEndL) > rc * rc)
                            continue;

                        int start = clusterTriStart[cl];
                        int end = clusterTriStart[cl + 1];
                        for (int k = start; k < end; k++)
                        {
                            int t = boneTriIndices[k];
                            int ti = t * 3;
                            GetSkinnedVertex(triangles[ti], out Vector3 p0, out Vector3 n0);
                            GetSkinnedVertex(triangles[ti + 1], out Vector3 p1, out Vector3 n1);
                            GetSkinnedVertex(triangles[ti + 2], out Vector3 p2, out Vector3 n2);

                            Vector3 e1 = p1 - p0;
                            Vector3 e2 = p2 - p0;
                            Vector3 geoN = Vector3.Cross(e1, e2);
                            if (geoN.sqrMagnitude < 1e-12f) continue;

                            Vector3 avgN = n0 + n1 + n2;
                            if (Vector3.Dot(geoN, avgN) < 0f) geoN = -geoN;

                            bool isBackface = Vector3.Dot(segDir, geoN) >= 0f;
                            if (isBackface && !checkBackfaceEscape)
                                continue;

                            Vector3 h = Vector3.Cross(segDir, e2);
                            float a = Vector3.Dot(e1, h);
                            if (Mathf.Abs(a) < 1e-8f) continue;

                            float invA = 1f / a;
                            Vector3 s = segStart - p0;
                            float u = invA * Vector3.Dot(s, h);
                            if (u < -0.002f || u > 1.002f) continue;

                            Vector3 q = Vector3.Cross(s, e1);
                            float v = invA * Vector3.Dot(segDir, q);
                            if (v < -0.002f || u + v > 1.002f) continue;

                            float dist = invA * Vector3.Dot(e2, q);
                            if (dist < 0f || dist > searchLimit)
                                continue;

                            if (isBackface)
                            {
                                if (dist < nearestBackfaceDist)
                                    nearestBackfaceDist = dist;
                                continue;
                            }

                            if (bestHit.hit && dist >= bestHit.dist)
                                continue;

                            float b1 = Mathf.Clamp01(u);
                            float b2 = Mathf.Clamp01(v);
                            float b0 = Mathf.Clamp01(1f - b1 - b2);
                            float sum = b0 + b1 + b2;
                            if (sum > 1e-6f) { b0 /= sum; b1 /= sum; b2 /= sum; }

                            Vector3 nMix = n0 * b0 + n1 * b1 + n2 * b2;
                            Vector3 hitNrm = nMix.sqrMagnitude > 1e-8f ? nMix.normalized : geoN.normalized;

                            bestHit.hit = true;
                            bestHit.surface = surfaceKind;
                            bestHit.isAnalyticPlug = false;
                            bestHit.dist = dist;
                            bestHit.posW = p0 * b0 + p1 * b1 + p2 * b2;
                            bestHit.nrmW = hitNrm;
                            bestHit.triIdx = t;
                            bestHit.b0 = b0;
                            bestHit.b1 = b1;
                            bestHit.b2 = b2;
                            searchLimit = dist;
                            hitAny = true;
                        }
                    }
                }

                if (checkBackfaceEscape && nearestBackfaceDist <= segLen + 0.002f && (!bestHit.hit || nearestBackfaceDist < bestHit.dist))
                    hitBackfaceCloser = true;

                return hitAny;
            }

            /// <summary>
            /// Detects whether nozzlePosW lies buried INSIDE this skinned mesh (e.g. horizontal plug tip pressed
            /// deep inside Milltina's ribcage in Kneel M0/M1) via Jordan inside/outside test along +nozzleAxisW,
            /// then traces backward along -nozzleAxisW to find the exact outermost front chest/cleavage skin surface!
            /// </summary>
            public bool DetectBuriedNozzleInsideTorso(
                Vector3 nozzlePosW,
                Vector3 nozzleAxisW,
                Vector3 chestFwdW,
                out SurfaceHit outerFrontEntry)
            {
                outerFrontEntry = default;
                if (!IsVisibleAndActive)
                    return false;

                // Step A: Forward ray from nozzlePosW along +nozzleAxisW (up to 35cm).
                // Inside a closed mesh, the VERY FIRST crossing along +nozzleAxisW is a BACK-FACE (Dot(axis, geoN) > 0).
                Vector3 fwdEnd = nozzlePosW + nozzleAxisW * 0.35f;
                float rMesh = meshWorldRadius + 0.01f;
                if (DistancePointToSegmentSq(meshWorldCenter, nozzlePosW, fwdEnd) > rMesh * rMesh)
                    return false;

                float firstFrontDist = float.MaxValue;
                float firstBackDist = float.MaxValue;
                Vector3 firstBackNrm = Vector3.zero;
                int bCount = boneHasTris.Length;

                for (int b = 0; b < bCount; b++)
                {
                    if (!boneHasTris[b]) continue;
                    float rb = boneWorldSphereRadius[b] + 0.01f;
                    if (DistancePointToSegmentSq(boneWorldSphereCenter[b], nozzlePosW, fwdEnd) > rb * rb)
                        continue;

                    int start = boneTriStart[b];
                    int end = boneTriStart[b + 1];
                    for (int k = start; k < end; k++)
                    {
                        int t = boneTriIndices[k];
                        int ti = t * 3;
                        GetSkinnedVertex(triangles[ti], out Vector3 p0, out Vector3 n0);
                        GetSkinnedVertex(triangles[ti + 1], out Vector3 p1, out Vector3 n1);
                        GetSkinnedVertex(triangles[ti + 2], out Vector3 p2, out Vector3 n2);

                        Vector3 e1 = p1 - p0;
                        Vector3 e2 = p2 - p0;
                        Vector3 geoN = Vector3.Cross(e1, e2);
                        if (geoN.sqrMagnitude < 1e-12f) continue;
                        if (Vector3.Dot(geoN, n0 + n1 + n2) < 0f) geoN = -geoN;

                        Vector3 h = Vector3.Cross(nozzleAxisW, e2);
                        float a = Vector3.Dot(e1, h);
                        if (Mathf.Abs(a) < 1e-8f) continue;
                        float invA = 1f / a;
                        Vector3 s = nozzlePosW - p0;
                        float u = invA * Vector3.Dot(s, h);
                        if (u < -0.002f || u > 1.002f) continue;
                        Vector3 q = Vector3.Cross(s, e1);
                        float v = invA * Vector3.Dot(nozzleAxisW, q);
                        if (v < -0.002f || u + v > 1.002f) continue;
                        float dist = invA * Vector3.Dot(e2, q);
                        if (dist < 0f || dist > 0.35f) continue;

                        if (Vector3.Dot(nozzleAxisW, geoN) < 0f)
                        {
                            if (dist < firstFrontDist) firstFrontDist = dist;
                        }
                        else
                        {
                            if (dist < firstBackDist)
                            {
                                firstBackDist = dist;
                                firstBackNrm = geoN.normalized;
                            }
                        }
                    }
                }

                // Trigger ONLY when nozzlePosW is genuinely buried inside the torso (first crossing is a back-face
                // >= 2.5cm ahead OR exiting Milltina's back), leaving open-air tips & thin Lap breast lips untouched!
                if (!(firstBackDist < firstFrontDist && firstBackDist < 0.35f))
                    return false;
                bool exitsBack = Vector3.Dot(firstBackNrm, chestFwdW) < -0.15f;
                bool deepInside = firstBackDist >= 0.025f;
                if (!exitsBack && !deepInside)
                    return false;

                // Step B: Trace backward from nozzlePosW along backDir = -nozzleAxisW (up to 25cm into open front air)
                // and locate the OUTERMOST outward-facing skin crossing (Dot(backDir, geoN) > 0) facing open air!
                Vector3 backDir = -nozzleAxisW;
                Vector3 backEnd = nozzlePosW + backDir * 0.25f;
                float farthestExitDist = -1f;

                for (int b = 0; b < bCount; b++)
                {
                    if (!boneHasTris[b]) continue;
                    float rb = boneWorldSphereRadius[b] + 0.01f;
                    if (DistancePointToSegmentSq(boneWorldSphereCenter[b], nozzlePosW, backEnd) > rb * rb)
                        continue;

                    int start = boneTriStart[b];
                    int end = boneTriStart[b + 1];
                    for (int k = start; k < end; k++)
                    {
                        int t = boneTriIndices[k];
                        int ti = t * 3;
                        GetSkinnedVertex(triangles[ti], out Vector3 p0, out Vector3 n0);
                        GetSkinnedVertex(triangles[ti + 1], out Vector3 p1, out Vector3 n1);
                        GetSkinnedVertex(triangles[ti + 2], out Vector3 p2, out Vector3 n2);

                        Vector3 e1 = p1 - p0;
                        Vector3 e2 = p2 - p0;
                        Vector3 geoN = Vector3.Cross(e1, e2);
                        if (geoN.sqrMagnitude < 1e-12f) continue;
                        if (Vector3.Dot(geoN, n0 + n1 + n2) < 0f) geoN = -geoN;

                        // Outward-facing skin wall along backDir (normal faces front/open air!)
                        if (Vector3.Dot(backDir, geoN) <= 0f) continue;

                        Vector3 h = Vector3.Cross(backDir, e2);
                        float a = Vector3.Dot(e1, h);
                        if (Mathf.Abs(a) < 1e-8f) continue;
                        float invA = 1f / a;
                        Vector3 s = nozzlePosW - p0;
                        float u = invA * Vector3.Dot(s, h);
                        if (u < -0.002f || u > 1.002f) continue;
                        Vector3 q = Vector3.Cross(s, e1);
                        float v = invA * Vector3.Dot(backDir, q);
                        if (v < -0.002f || u + v > 1.002f) continue;
                        float dist = invA * Vector3.Dot(e2, q);
                        if (dist < 0f || dist > 0.25f) continue;

                        if (dist > farthestExitDist)
                        {
                            farthestExitDist = dist;
                            float b1 = Mathf.Clamp01(u);
                            float b2 = Mathf.Clamp01(v);
                            float b0 = Mathf.Clamp01(1f - b1 - b2);
                            float sum = b0 + b1 + b2;
                            if (sum > 1e-6f) { b0 /= sum; b1 /= sum; b2 /= sum; }
                            Vector3 nMix = n0 * b0 + n1 * b1 + n2 * b2;
                            outerFrontEntry.hit = true;
                            outerFrontEntry.surface = SurfaceKind.MilltinaBody;
                            outerFrontEntry.dist = dist;
                            outerFrontEntry.posW = p0 * b0 + p1 * b1 + p2 * b2;
                            outerFrontEntry.nrmW = nMix.sqrMagnitude > 1e-8f ? nMix.normalized : geoN.normalized;
                            outerFrontEntry.triIdx = t;
                            outerFrontEntry.b0 = b0;
                            outerFrontEntry.b1 = b1;
                            outerFrontEntry.b2 = b2;
                        }
                    }
                }

                return outerFrontEntry.hit;
            }

            /// <summary>
            /// Walks a point (triIdx, b0, b1, b2) across curved welded triangles by tangent displacement deltaW.
            /// Guarantees 0.00mm surface floating across breasts, face, neck, partner belly, or curved plug!
            /// </summary>
            public float WalkSurface(
                ref int triIdx,
                ref float b0,
                ref float b1,
                ref float b2,
                ref Vector3 tangentVelW,
                Vector3 deltaW,
                int maxHops)
            {
                if (!IsVisibleAndActive || triIdx < 0 || triIdx >= triCount)
                    return 0f;

                float totalMoved = 0f;
                Vector3 remDelta = deltaW;
                int prevTri = -1;

                for (int hop = 0; hop < maxHops; hop++)
                {
                    if (remDelta.sqrMagnitude < 1e-10f)
                        break;

                    int ti = triIdx * 3;
                    GetSkinnedVertex(triangles[ti], out Vector3 p0, out Vector3 n0);
                    GetSkinnedVertex(triangles[ti + 1], out Vector3 p1, out Vector3 n1);
                    GetSkinnedVertex(triangles[ti + 2], out Vector3 p2, out Vector3 n2);

                    Vector3 curP = p0 * b0 + p1 * b1 + p2 * b2;
                    Vector3 triGeoN = Vector3.Cross(p1 - p0, p2 - p0);
                    if (triGeoN.sqrMagnitude < 1e-12f) break;
                    triGeoN.Normalize();
                    if (Vector3.Dot(triGeoN, n0 + n1 + n2) < 0f) triGeoN = -triGeoN;

                    Vector3 projDelta = remDelta - triGeoN * Vector3.Dot(remDelta, triGeoN);
                    if (projDelta.sqrMagnitude < 1e-10f)
                        break;

                    Vector3 targetP = curP + projDelta;
                    ComputeBarycentric(targetP, p0, p1, p2, out float nb0, out float nb1, out float nb2);

                    if (nb0 >= 0f && nb1 >= 0f && nb2 >= 0f)
                    {
                        b0 = nb0; b1 = nb1; b2 = nb2;
                        Vector3 newP = p0 * b0 + p1 * b1 + p2 * b2;
                        totalMoved += Vector3.Distance(curP, newP);
                        break;
                    }

                    // Find the most crossed edge (most negative barycentric component)
                    int exitEdge = 0;
                    float minB = nb0;
                    if (nb1 < minB) { minB = nb1; exitEdge = 1; }
                    if (nb2 < minB) { minB = nb2; exitEdge = 2; }

                    // Fraction along step where ray hits that edge
                    float curComp = exitEdge == 0 ? b0 : (exitEdge == 1 ? b1 : b2);
                    float denom = curComp - minB;
                    float tFrac = denom > 1e-6f ? Mathf.Clamp01(curComp / denom) : 0f;

                    Vector3 edgeHitP = Vector3.Lerp(curP, targetP, tFrac);
                    totalMoved += Vector3.Distance(curP, edgeHitP);

                    int nextTri = triNeighbors[triIdx * 3 + exitEdge];
                    if (nextTri < 0 || nextTri == prevTri)
                    {
                        // True open mesh boundary -> clamp cleanly onto boundary edge & damp velocity
                        ClampBarycentric(ref nb0, ref nb1, ref nb2);
                        b0 = nb0; b1 = nb1; b2 = nb2;
                        tangentVelW *= 0.25f;
                        break;
                    }

                    // Cross into neighbor triangle and parallel-transport remaining displacement + velocity onto its plane!
                    int nti = nextTri * 3;
                    GetSkinnedVertex(triangles[nti], out Vector3 np0, out Vector3 nn0);
                    GetSkinnedVertex(triangles[nti + 1], out Vector3 np1, out Vector3 nn1);
                    GetSkinnedVertex(triangles[nti + 2], out Vector3 np2, out Vector3 nn2);

                    Vector3 nextGeoN = Vector3.Cross(np1 - np0, np2 - np0);
                    if (nextGeoN.sqrMagnitude < 1e-12f)
                    {
                        ClampBarycentric(ref nb0, ref nb1, ref nb2);
                        b0 = nb0; b1 = nb1; b2 = nb2;
                        break;
                    }
                    nextGeoN.Normalize();
                    if (Vector3.Dot(nextGeoN, nn0 + nn1 + nn2) < 0f) nextGeoN = -nextGeoN;

                    Quaternion bendRot = Quaternion.FromToRotation(triGeoN, nextGeoN);
                    remDelta = bendRot * (projDelta * (1f - tFrac));
                    tangentVelW = bendRot * tangentVelW;

                    ComputeBarycentric(edgeHitP, np0, np1, np2, out float eb0, out float eb1, out float eb2);
                    ClampBarycentric(ref eb0, ref eb1, ref eb2);

                    prevTri = triIdx;
                    triIdx = nextTri;
                    b0 = eb0; b1 = eb1; b2 = eb2;
                }

                return totalMoved;
            }

            private static void ComputeBarycentric(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out float u, out float v, out float w)
            {
                Vector3 v0 = b - a;
                Vector3 v1 = c - a;
                Vector3 v2 = p - a;
                float d00 = Vector3.Dot(v0, v0);
                float d01 = Vector3.Dot(v0, v1);
                float d11 = Vector3.Dot(v1, v1);
                float d20 = Vector3.Dot(v2, v0);
                float d21 = Vector3.Dot(v2, v1);
                float denom = d00 * d11 - d01 * d01;
                if (Mathf.Abs(denom) < 1e-12f)
                {
                    u = 0.3334f; v = 0.3333f; w = 0.3333f;
                    return;
                }
                v = (d11 * d20 - d01 * d21) / denom;
                w = (d00 * d21 - d01 * d20) / denom;
                u = 1f - v - w;
            }

            private static void ClampBarycentric(ref float b0, ref float b1, ref float b2)
            {
                b0 = Mathf.Max(0f, b0);
                b1 = Mathf.Max(0f, b1);
                b2 = Mathf.Max(0f, b2);
                float sum = b0 + b1 + b2;
                if (sum > 1e-6f)
                {
                    b0 /= sum; b1 /= sum; b2 /= sum;
                }
                else
                {
                    b0 = 0.3334f; b1 = 0.3333f; b2 = 0.3333f;
                }
            }

            private static float DistancePointToSegmentSq(Vector3 p, Vector3 a, Vector3 b)
            {
                Vector3 ab = b - a;
                float ab2 = ab.sqrMagnitude;
                if (ab2 < 1e-10f) return (p - a).sqrMagnitude;
                float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab2);
                Vector3 closest = a + ab * t;
                return (p - closest).sqrMagnitude;
            }
        }

        public const int SceneIndexKneel = 0;
        public const int SceneIndexNipple = 1;
        public const int SceneIndexLap = 2;
        public const int SceneIndexAllFours = 3;
        public const int SceneIndexSupine = 4;

        private const int MaxStreamNodes = 160;
        private const int MaxBlobs = 320;
        private const int MaxDripRivulets = 40;
        private const int MaxAnchorsPerRivulet = 24;
        private const int RivuletArcSegs = 5;
        private const int MaxRivuletVerts = 5200;
        private const int MaxRivuletTris = 24000;
        private const int TubeSides = 8;
        private const int MaxStreamVerts = 5600;
        private const int MaxStreamTris = 28000;

        private static readonly float[] RivArcCos = { 1.0f, 0.70710678f, 0.0f, -0.70710678f, -1.0f };
        private static readonly float[] RivArcSin = { 0.0f, 0.70710678f, 1.0f, 0.70710678f, 0.0f };
        private static readonly float[] RivArcUvY = { 0.0f, 0.74f, 0.96f, 0.74f, 0.0f };

        private static readonly Vector3 LiquidGravityW = new Vector3(0f, -6.8f, 0f);
        private static readonly int PropCumPlugPushId = Shader.PropertyToID("_CumPlugPush");

        // 3 pulsating spurt emission windows inside 2.42s Exec (ends at 1.76s so all flying ropes arc & land naturally by 2.42s)
        private static readonly float[] PulseStartSec = { 0.02f, 0.68f, 1.36f };
        private static readonly float[] PulseEndSec = { 0.42f, 1.08f, 1.76f };

        [Header("Profile & Scene References")]
        [SerializeField] private GPZCumAnimationProfile profile;
        [SerializeField] private PlayableVoiceAndCountdownController voiceController;
        [SerializeField] private SettingsMenuController menuController;
        [SerializeField] private CharacterAppearanceController appearanceController;

        [Header("Cohesive Liquid Jet Tuning")]
        [Range(0.25f, 3.0f)] [SerializeField] private float jetScaleMultiplier = 1.0f;
        [Tooltip("Forward offset (meters) along plug axis from plug tip for liquid jet nozzle origin.")]
        [SerializeField] private float jetTipForwardOffsetMeters = 0.004f;
        [Range(0.4f, 2.2f)] [SerializeField] private float jetSpeedMultiplier = 1.0f;

        [Header("Attached Cohesive Liquid Tuning")]
        [Range(0.5f, 2.0f)] [SerializeField] private float liquidScaleMultiplier = 1.0f;
        [Range(0.2f, 2.5f)] [SerializeField] private float dripSpeedMultiplier = 1.0f;
        [Tooltip("Minimum visual plug radius (meters) when falling back to analytic capsule surface attachment.")]
        [Range(0.014f, 0.035f)] [SerializeField] private float minVisualPlugRadiusMeters = 0.0185f;

        private InputAction _clearAction;
        private bool _eventsBound;
        private SettingsMenuInputAndPlacement _cachedMenuInputPlace;
        private SceneTransitionFader _cachedSceneFader;

        // Decoupled Liquid Jet & Attached Pool runtime state
        private bool _jetActive;
        private bool _jetIsAdditive;
        private float _jetTimeSec;
        private float _jetEmitAccumSec;
        private int _jetWaveCounter;
        private int _jetNodesEmittedThisWave;
        private int _jetImpactCountThisWave;
        private int _currentChainPulse = -1;
        private int _currentChainId;
        private int _currentChainSeq;
        private float _waveAxisDotSum;
        private int _waveAxisDotCount;
        private CumPhase _poolPhase = CumPhase.None;
        private float _poolTimeSec;
        private float _clearFade01 = 1f;

        // Deterministic PRNG
        private uint _rngState = 0x51A7C3D9u;

        // Runtime objects (never mutates prefabs)
        private GameObject _runtimeRoot;

        // Continuous 3D Tubular Liquid Stream Mesh + Leading Break-off Slugs
        private Mesh _jetStreamMesh;
        private MeshFilter _jetStreamFilter;
        private MeshRenderer _jetStreamRenderer;
        private ParticleSystem _jetSlugsPs;
        private ParticleSystemRenderer _jetSlugsPsRenderer;

        // Attached Cohesive Puddles + Surface-Locked GPU-Deformation-Tracking 3D Drip Rivulet Mesh
        private ParticleSystem _blobsPs;
        private ParticleSystemRenderer _blobsPsRenderer;
        private Mesh _dripRivuletMesh;
        private MeshFilter _dripRivuletFilter;
        private MeshRenderer _dripRivuletRenderer;

        // Preallocated zero-GC simulation, stream mesh & surface-locked rivulet buffers
        private readonly StreamNode[] _streamNodes = new StreamNode[MaxStreamNodes];
        private readonly int[] _chainOrderBuf = new int[MaxStreamNodes];
        private readonly int[] _subRopeBuf = new int[MaxStreamNodes];
        private readonly Vector3[] _streamVerts = new Vector3[MaxStreamVerts];
        private readonly Vector3[] _streamNrms = new Vector3[MaxStreamVerts];
        private readonly Vector2[] _streamUvs = new Vector2[MaxStreamVerts];
        private readonly Color32[] _streamCols = new Color32[MaxStreamVerts];
        private readonly int[] _streamTris = new int[MaxStreamTris];

        private readonly ParticleSystem.Particle[] _jetSlugBuf = new ParticleSystem.Particle[MaxStreamNodes];
        private readonly ViscousBlob[] _blobs = new ViscousBlob[MaxBlobs];
        private readonly ParticleSystem.Particle[] _blobParticleBuf = new ParticleSystem.Particle[MaxBlobs];

        private readonly DripRivulet[] _rivulets = new DripRivulet[MaxDripRivulets];
        private readonly RivuletAnchor[] _rivuletAnchors = new RivuletAnchor[MaxDripRivulets * MaxAnchorsPerRivulet];
        private readonly Vector3[] _rivuletRebuiltBasePos = new Vector3[MaxDripRivulets * MaxAnchorsPerRivulet];
        private readonly Vector3[] _rivuletVerts = new Vector3[MaxRivuletVerts];
        private readonly Vector3[] _rivuletNrms = new Vector3[MaxRivuletVerts];
        private readonly Vector2[] _rivuletUvs = new Vector2[MaxRivuletVerts];
        private readonly Color32[] _rivuletCols = new Color32[MaxRivuletVerts];
        private readonly int[] _rivuletTris = new int[MaxRivuletTris];
        private readonly Vector3[] _rivTmpPos = new Vector3[MaxAnchorsPerRivulet];
        private readonly Vector3[] _rivTmpNrm = new Vector3[MaxAnchorsPerRivulet];
        private readonly float[] _rivTmpW = new float[MaxAnchorsPerRivulet];
        private readonly float[] _rivTmpH = new float[MaxAnchorsPerRivulet];
        private readonly float[] _rivTmpOff = new float[MaxAnchorsPerRivulet];

        // Telemetry
        private int _activeJetNodeCount;
        private int _activeJetSlugCount;
        private int _activeJetStreamVertCount;
        private int _jetLandedCount;
        private int _activeBlobCount;
        private int _activeMilltinaBodyBlobCount;
        private int _activeMilltinaFaceBlobCount;
        private int _activePlugBlobCount;
        private int _activePartnerBlobCount;
        private int _activeDripTrailCount;
        private int _activeRivuletVertCount;
        private float _meanDripTravelMeters;
        private Vector3 _activeLiquidCenterWorld;
        private Vector3 _activeMilltinaLiquidCenterWorld;
        private Vector3 _activePartnerLiquidCenterWorld;
        private Vector3 _activePlugLiquidCenterWorld;

        // Bound character / partner / live plug skinned colliders
        private Transform _boundCharacterRoot;
        private Transform _boundPartnerRoot;
        private MilltinaNoBraBodyShape _boundBodyShape = (MilltinaNoBraBodyShape)(-1);
        private int _lastObservedSceneIndex = -1;
        private GPZOpenXRContactBridge _cachedGpzBridge;
        private SoftBodyBreastController _cachedSoftBody;
        private RuntimePlugVisualController _cachedPlugVisual;
        private KneelUprightPartnerController _cachedKneelCtrl;
        private SkinnedMeshRenderer _boundPlugSmr;
        private SkinnedMeshRenderer _boundPartnerSmr;

        // Strictly gated Scene 0 (Kneel) M0/M1 Cleavage-Root Well-Up per-frame state
        private bool _frameKneelCleavageRootMode;
        private Vector3 _frameCleavageRootPosW;
        private Vector3 _frameCleavageRootNrmW = Vector3.forward;
        private SurfaceHit _frameCleavageRootHit;
        private bool _hasCachedKneelRootTri;
        private int _cachedKneelRootTriIdx;
        private float _cachedKneelRootB0;
        private float _cachedKneelRootB1;
        private float _cachedKneelRootB2;
        private int _cachedKneelRootMotionIdx = -1;
        private int _kneelWellUpStepIdx;

        private readonly LiveSkinnedSurfaceCollider _bodyCollider = new LiveSkinnedSurfaceCollider();
        private readonly LiveSkinnedSurfaceCollider _faceCollider = new LiveSkinnedSurfaceCollider();
        private readonly LiveSkinnedSurfaceCollider _plugCollider = new LiveSkinnedSurfaceCollider();
        private readonly LiveSkinnedSurfaceCollider _partnerCollider = new LiveSkinnedSurfaceCollider();

        private MaterialPropertyBlock _liquidMpb;

        // Live plug pose cache for current frame
        private bool _framePlugCapsuleValid;
        private bool _framePlugSurfaceAvailable;
        private bool _framePlugUsingRealMesh;
        private Vector3 _framePlugBase;
        private Vector3 _framePlugAxis = Vector3.forward;
        private float _framePlugLen = 0.135f;
        private float _framePlugRad = 0.0185f;
        private Vector3 _framePlugOutBias = Vector3.forward;

        // Public diagnostics / read-only telemetry
        public GPZCumAnimationProfile Profile => profile;
        public CumPhase PoolPhase => _poolPhase;
        public bool JetActive => _jetActive;
        public CumPhase Phase
        {
            get
            {
                if (_poolPhase == CumPhase.Clear) return CumPhase.Clear;
                if (_jetActive) return CumPhase.Exec;
                if (_poolPhase == CumPhase.Stay || _poolPhase == CumPhase.Exec) return CumPhase.Stay;
                return CumPhase.None;
            }
        }
        public float PhaseTimeSec => _jetActive ? _jetTimeSec : _poolTimeSec;
        public float PoolTimeSec => _poolTimeSec;
        public float ExecDurationSec => profile != null && profile.execPhase != null ? profile.execPhase.durationSec : 2.42f;
        public float StayDurationSec => profile != null && profile.stayPhase != null ? profile.stayPhase.durationSec : 20.0f;
        public float ClearDurationSec => profile != null && profile.clearPhase != null ? profile.clearPhase.durationSec : 0.8f;
        public bool IsVisible => _jetActive || _poolPhase != CumPhase.None;
        public bool JetVisible => (_jetStreamRenderer != null && _jetStreamRenderer.enabled && _activeJetStreamVertCount > 0)
            || (_jetSlugsPsRenderer != null && _jetSlugsPsRenderer.enabled && _activeJetSlugCount > 0);
        public bool PoolVisible => _blobsPsRenderer != null && _blobsPsRenderer.enabled && _activeBlobCount > 0 && LastPoolAlpha > 0.002f;
        public int TriggerCount { get; private set; }
        public int ClearCount { get; private set; }
        public MilltinaNoBraBodyShape ActiveVariantShape => _boundBodyShape;
        public bool IsPartnerColliderActive => _partnerCollider.IsVisibleAndActive;
        public int ActiveSceneIndex => ResolveCurrentSceneIndex();
        public bool LastNozzleUsedBuriedGuard { get; private set; }
        public bool LastNozzleUsedCleavageRootSpread { get; private set; }
        public Vector3 LastCleavageRootWorldPos { get; private set; }
        public bool BodyColliderHasGpzMask => _bodyCollider.hasGpzMask;
        public bool BodyColliderHasActiveGpzDeform => _bodyCollider.HasActiveGpzDeformer;
        public Vector3 LastJetWorldPos { get; private set; }
        public Vector3 LastJetWorldForward { get; private set; } = Vector3.forward;
        public Vector3 LastJetEmitDirWorld { get; private set; } = Vector3.forward;
        public float LastWaveMeanAxisAlignmentDot => _waveAxisDotCount > 0 ? (_waveAxisDotSum / _waveAxisDotCount) : 0f;
        public float LastJetAlpha { get; private set; }
        public float LastPoolAlpha { get; private set; }
        public int ActiveJetNodeCount => _activeJetNodeCount;
        public int ActiveJetSlugCount => _activeJetSlugCount;
        public int ActiveJetStreamVertexCount => _activeJetStreamVertCount;
        public int JetLandedCount => _jetLandedCount;
        public int ActiveBlobCount => _activeBlobCount;
        public int ActiveMilltinaBodyBlobCount => _activeMilltinaBodyBlobCount;
        public int ActiveMilltinaFaceBlobCount => _activeMilltinaFaceBlobCount;
        public int ActiveMilltinaBlobCount => _activeMilltinaBodyBlobCount + _activeMilltinaFaceBlobCount;
        public int ActivePlugBlobCount => _activePlugBlobCount;
        public int ActivePartnerBlobCount => _activePartnerBlobCount;
        public int ActiveDripTrailCount => _activeDripTrailCount;
        public int ActiveDripRivuletVertexCount => _activeRivuletVertCount;
        public float MeanDripTravelMeters => _meanDripTravelMeters;
        public Vector3 ActiveLiquidCenterWorld => _activeLiquidCenterWorld;
        public Vector3 ActiveMilltinaLiquidCenterWorld => _activeMilltinaLiquidCenterWorld;
        public Vector3 ActivePartnerLiquidCenterWorld => _activePartnerLiquidCenterWorld;
        public Vector3 ActivePlugLiquidCenterWorld => _activePlugLiquidCenterWorld;
        public bool LastPlugSurfaceActive => _framePlugSurfaceAvailable;
        public bool LastPlugUsingRealMesh => _framePlugUsingRealMesh;
        public Vector3 LastPlugBaseWorld => _framePlugBase;
        public Vector3 LastPlugAxisWorld => _framePlugAxis;
        public float LastPlugRadius => _framePlugRad;
        public float LastPlugLength => _framePlugLen;
        public MeshRenderer JetStreamMeshRenderer => _jetStreamRenderer;
        public ParticleSystemRenderer JetSlugsParticleRenderer => _jetSlugsPsRenderer;
        public ParticleSystem BlobsParticleSystem => _blobsPs;
        public ParticleSystemRenderer BlobsParticleRenderer => _blobsPsRenderer;
        public MeshRenderer DripRivuletMeshRenderer => _dripRivuletRenderer;
        public bool HasCompleteAssets => profile != null && profile.IsComplete;

        public void EditorBindReferences(
            GPZCumAnimationProfile animProfile,
            PlayableVoiceAndCountdownController voice,
            SettingsMenuController menu,
            CharacterAppearanceController appearance)
        {
            profile = animProfile;
            voiceController = voice;
            menuController = menu;
            appearanceController = appearance;
        }

        public void SetJetRenderersEnabledForCapture(bool enabled)
        {
            if (_jetStreamRenderer != null) _jetStreamRenderer.enabled = enabled && _activeJetStreamVertCount > 0;
            if (_jetSlugsPsRenderer != null) _jetSlugsPsRenderer.enabled = enabled && _activeJetSlugCount > 0;
        }

        public void SetLiquidRenderersEnabledForCapture(bool enabled)
        {
            if (_blobsPsRenderer != null) _blobsPsRenderer.enabled = enabled && _activeBlobCount > 0;
            if (_dripRivuletRenderer != null) _dripRivuletRenderer.enabled = enabled && _activeRivuletVertCount > 0;
        }

        /// <summary>
        /// Diagnostic helper: measures exact max distance (meters) from every active plug-attached blob
        /// to the live plug surface (proves zero empty-air floating on the plug).
        /// </summary>
        public float ComputeMaxPlugBlobSurfaceErrorMeters()
        {
            if (!_framePlugSurfaceAvailable || _activePlugBlobCount == 0)
                return 0f;

            float maxErr = 0f;
            for (int i = 0; i < MaxBlobs; i++)
            {
                if (!_blobs[i].active || _blobs[i].surface != SurfaceKind.LivePlug)
                    continue;

                if (!_blobs[i].isAnalyticPlug && _plugCollider.IsVisibleAndActive)
                {
                    if (_plugCollider.EvaluateTriangle(_blobs[i].triIdx, _blobs[i].b0, _blobs[i].b1, _blobs[i].b2, out Vector3 exactP, out _))
                    {
                        float err = Vector3.Distance(_blobs[i].lastWorldPos, exactP);
                        if (err > maxErr) maxErr = err;
                    }
                    continue;
                }

                if (!_framePlugCapsuleValid) continue;
                Vector3 p = _blobs[i].lastWorldPos;
                Vector3 rel = p - _framePlugBase;
                float t = Mathf.Clamp(Vector3.Dot(rel, _framePlugAxis), 0f, _framePlugLen);
                Vector3 q = _framePlugBase + _framePlugAxis * t;
                float radial = Vector3.Distance(p, q);
                float errCap = Mathf.Abs(radial - _framePlugRad);
                if (t > _framePlugLen - _framePlugRad * 1.15f)
                {
                    Vector3 tipSphereC = _framePlugBase + _framePlugAxis * Mathf.Max(0f, _framePlugLen - _framePlugRad);
                    errCap = Mathf.Min(errCap, Mathf.Abs(Vector3.Distance(p, tipSphereC) - _framePlugRad));
                }
                if (errCap > maxErr) maxErr = errCap;
            }
            return maxErr;
        }

        /// <summary>
        /// Diagnostic helper: measures exact max distance (meters) from every active attached blob across
        /// ALL surfaces (Milltina Body/Face, Live Plug, Partner Body) to its exact live skinned triangle/capsule.
        /// </summary>
        public float ComputeMaxAttachedBlobSurfaceErrorMeters()
        {
            float maxErr = 0f;
            for (int i = 0; i < MaxBlobs; i++)
            {
                if (!_blobs[i].active) continue;
                if (EvaluateBlobSurface(in _blobs[i], out Vector3 exactP, out _))
                {
                    float err = Vector3.Distance(_blobs[i].lastWorldPos, exactP);
                    if (err > maxErr) maxErr = err;
                }
            }
            return maxErr;
        }

        /// <summary>
        /// Diagnostic helper: counts how many Milltina-attached blobs sit on her BACK side
        /// (behind chest bone along -chestFwd AND with outward normal pointing backward Dot(nrm, chestFwd) < -0.25).
        /// </summary>
        public void CountMilltinaFrontVsBackBlobs(
            out int frontCount,
            out int backCount,
            out float minSignedFrontMeters,
            out float minNormalFwdDot)
        {
            frontCount = 0;
            backCount = 0;
            minSignedFrontMeters = float.MaxValue;
            minNormalFwdDot = float.MaxValue;

            Transform ch = _cachedSoftBody != null ? _cachedSoftBody.chestBone : null;
            if (ch == null) return;
            Vector3 chPos = ch.position;
            Vector3 chFwd = ch.forward.sqrMagnitude > 1e-6f ? ch.forward.normalized : Vector3.forward;

            for (int i = 0; i < MaxBlobs; i++)
            {
                if (!_blobs[i].active) continue;
                if (_blobs[i].surface != SurfaceKind.MilltinaBody && _blobs[i].surface != SurfaceKind.MilltinaFace)
                    continue;
                float signedFwd = Vector3.Dot(_blobs[i].lastWorldPos - chPos, chFwd);
                float nrmDot = Vector3.Dot(_blobs[i].lastWorldNormal, chFwd);
                if (signedFwd < minSignedFrontMeters) minSignedFrontMeters = signedFwd;
                if (nrmDot < minNormalFwdDot) minNormalFwdDot = nrmDot;
                if (signedFwd < -0.02f && nrmDot < -0.25f)
                    backCount++;
                else
                    frontCount++;
            }
            if (frontCount == 0 && backCount == 0)
            {
                minSignedFrontMeters = 0f;
                minNormalFwdDot = 0f;
            }
        }

        /// <summary>
        /// Diagnostic helper: measures exact max distance (meters) from every active 3D drip rivulet anchor
        /// to its exact live GPU-deformed skinned triangle/capsule surface (proves 0.00mm floating under GPU dents!).
        /// </summary>
        public float ComputeMaxDripRivuletSurfaceErrorMeters()
        {
            float maxErr = 0f;
            for (int r = 0; r < MaxDripRivulets; r++)
            {
                if (!_rivulets[r].active || _rivulets[r].anchorCount < 2)
                    continue;
                if (!IsSurfaceCurrentlyVisible(_rivulets[r].surface, _rivulets[r].isAnalyticPlug))
                    continue;

                int baseIdx = r * MaxAnchorsPerRivulet;
                int cnt = _rivulets[r].anchorCount;
                for (int a = 0; a < cnt; a++)
                {
                    if (EvaluateAnchorSurface(_rivulets[r].surface, _rivulets[r].isAnalyticPlug, in _rivuletAnchors[baseIdx + a], out Vector3 exactP, out _))
                    {
                        float err = Vector3.Distance(_rivuletRebuiltBasePos[baseIdx + a], exactP);
                        if (err > maxErr) maxErr = err;
                    }
                }
            }
            return maxErr;
        }

        /// <summary>
        /// Diagnostic helper: measures exact max distance from every rebuilt 3D drip rivulet mesh vertex
        /// to its anchor's live GPU-deformed surface point (should be <= ~3.5mm = skinOffset + crownHeight + halfWidth).
        /// </summary>
        public float ComputeMaxDripRivuletMeshToSurfaceMeters()
        {
            if (_activeRivuletVertCount <= 0) return 0f;
            float maxDist = 0f;
            int vCursor = 0;
            for (int r = 0; r < MaxDripRivulets; r++)
            {
                if (!_rivulets[r].active || _rivulets[r].anchorCount < 2) continue;
                if (!IsSurfaceCurrentlyVisible(_rivulets[r].surface, _rivulets[r].isAnalyticPlug)) continue;
                int baseIdx = r * MaxAnchorsPerRivulet;
                int cnt = _rivulets[r].anchorCount;
                for (int a = 0; a < cnt; a++)
                {
                    if (!EvaluateAnchorSurface(_rivulets[r].surface, _rivulets[r].isAnalyticPlug, in _rivuletAnchors[baseIdx + a], out Vector3 exactP, out _))
                        continue;
                    if (vCursor + RivuletArcSegs > _activeRivuletVertCount) return maxDist;
                    // Check center crown vertex (offset 2 in 5-vertex arc) directly above exactP!
                    float dCrown = Vector3.Distance(_rivuletVerts[vCursor + 2], exactP);
                    if (dCrown > maxDist) maxDist = dCrown;
                    vCursor += RivuletArcSegs;
                }
            }
            return maxDist;
        }

        /// <summary>
        /// Diagnostic helper: copies active MilltinaBody blob world positions (indexed cleanly for before/after GPU dent delta tests).
        /// </summary>
        public void CopyActiveMilltinaBodyBlobPositions(List<Vector3> outPositions)
        {
            if (outPositions == null) return;
            outPositions.Clear();
            for (int i = 0; i < MaxBlobs; i++)
            {
                if (_blobs[i].active && _blobs[i].surface == SurfaceKind.MilltinaBody)
                    outPositions.Add(_blobs[i].lastWorldPos);
            }
        }

        /// <summary>
        /// Diagnostic helper: copies all active rebuilt 3D drip rivulet world vertices (for before/after GPU dent delta tests).
        /// </summary>
        public void CopyActiveRivuletVertices(List<Vector3> outVertices)
        {
            if (outVertices == null) return;
            outVertices.Clear();
            for (int i = 0; i < _activeRivuletVertCount; i++)
                outVertices.Add(_rivuletVerts[i]);
        }

        /// <summary>
        /// Diagnostic helper: counts how many Milltina-attached blobs spread onto her Left breast vs Right breast
        /// around the cleavage root, and their mean distance from the cleavage root (cm).
        /// </summary>
        public void CountMilltinaLeftRightCleavageBlobs(out int leftCount, out int rightCount, out float meanDistFromRootCm)
        {
            leftCount = 0;
            rightCount = 0;
            meanDistFromRootCm = 0f;

            Transform ch = _cachedSoftBody != null ? _cachedSoftBody.chestBone : null;
            if (ch == null) return;
            Vector3 chRight = ch.right.sqrMagnitude > 1e-6f ? ch.right.normalized : Vector3.right;
            Vector3 rootRef = LastCleavageRootWorldPos != Vector3.zero
                ? LastCleavageRootWorldPos
                : ((_cachedSoftBody.breastLeft != null && _cachedSoftBody.breastRight != null)
                    ? 0.5f * (_cachedSoftBody.breastLeft.position + _cachedSoftBody.breastRight.position)
                    : ch.position);

            int total = 0;
            float distSum = 0f;
            for (int i = 0; i < MaxBlobs; i++)
            {
                if (!_blobs[i].active) continue;
                if (_blobs[i].surface != SurfaceKind.MilltinaBody && _blobs[i].surface != SurfaceKind.MilltinaFace)
                    continue;
                Vector3 rel = _blobs[i].lastWorldPos - rootRef;
                float lat = Vector3.Dot(rel, chRight);
                if (lat < -0.002f) leftCount++;
                else if (lat > 0.002f) rightCount++;
                else { leftCount++; rightCount++; }
                distSum += rel.magnitude;
                total++;
            }
            if (total > 0)
                meanDistFromRootCm = (distSum / total) * 100f;
        }

        /// <summary>
        /// Diagnostic helper: measures how many Milltina-attached blobs are directly visible from an OVERHEAD / TOP-DOWN
        /// standing partner POV (upward-facing normal AND unoccluded line-of-sight from +Y above Milltina's chest!).
        /// </summary>
        public void CountMilltinaTopVisibleCleavageBlobs(
            out int topVisibleCount,
            out int totalMilltinaCount,
            out float meanHeightAboveBreastMidCm,
            out float meanNormalUpY)
        {
            topVisibleCount = 0;
            totalMilltinaCount = 0;
            meanHeightAboveBreastMidCm = 0f;
            meanNormalUpY = 0f;

            Transform ch = _cachedSoftBody != null ? _cachedSoftBody.chestBone : null;
            if (ch == null) return;
            Vector3 bMid = (_cachedSoftBody.breastLeft != null && _cachedSoftBody.breastRight != null)
                ? 0.5f * (_cachedSoftBody.breastLeft.position + _cachedSoftBody.breastRight.position)
                : ch.position;

            // Ensure body collider spheres are fresh for top-down line-of-sight raycasts
            _bodyCollider.BeginFrame(true, _cachedGpzBridge);

            float dySum = 0f;
            float nySum = 0f;
            // Exact standing VR partner overhead POV (~52 deg looking down onto Milltina's upper cleavage, clear of her chin/neck)
            Vector3 viewFromAboveDir = (Vector3.up * 0.79f + (ch.forward.sqrMagnitude > 1e-6f ? ch.forward.normalized : Vector3.forward) * 0.61f).normalized;

            for (int i = 0; i < MaxBlobs; i++)
            {
                if (!_blobs[i].active) continue;
                if (_blobs[i].surface != SurfaceKind.MilltinaBody && _blobs[i].surface != SurfaceKind.MilltinaFace)
                    continue;

                totalMilltinaCount++;
                Vector3 p = _blobs[i].lastWorldPos;
                Vector3 n = _blobs[i].lastWorldNormal;
                dySum += (p.y - bMid.y);
                nySum += n.y;

                // Upward/top-front facing AND clear line-of-sight from overhead standing partner POV!
                if (Vector3.Dot(n, viewFromAboveDir) > 0.12f)
                {
                    Vector3 rayStart = p + viewFromAboveDir * 0.32f;
                    Vector3 rayEnd = p + viewFromAboveDir * 0.006f;
                    SurfaceHit occ = default;
                    bool occluded = _bodyCollider.RaycastSegment(rayStart, rayEnd, 0.314f, SurfaceKind.MilltinaBody, ref occ);
                    if (!occluded)
                        topVisibleCount++;
                }
            }

            if (totalMilltinaCount > 0)
            {
                meanHeightAboveBreastMidCm = (dySum / totalMilltinaCount) * 100f;
                meanNormalUpY = nySum / totalMilltinaCount;
            }
        }

        private void Awake()
        {
            ResolveReferencesIfNeeded();
            SetupInputActions();
            BindEvents();
        }

        private void Start()
        {
            if (!Application.isPlaying)
                return;
            ResolveReferencesIfNeeded();
            if (HasCompleteAssets)
                EnsureBoundToActiveSurfaces(forceRebind: false);
        }

        private void OnEnable()
        {
            if (DemoEditionPolicy.IsDemoEdition)
            {
                if (Application.isPlaying)
                    enabled = false;
                return;
            }
            ResolveReferencesIfNeeded();
            SetupInputActions();
            BindEvents();
            _clearAction?.Enable();
        }

        private void OnDisable()
        {
            _clearAction?.Disable();
            UnbindEvents();
        }

        private void OnDestroy()
        {
            UnbindEvents();
            if (_clearAction != null)
            {
                _clearAction.performed -= OnClearInputPerformed;
                _clearAction.Dispose();
                _clearAction = null;
            }
            DestroyRuntimeObjects();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
                return;

            StepSimulation(Time.deltaTime);
        }

        private void SetupInputActions()
        {
            if (_clearAction != null)
                return;

            _clearAction = new InputAction("ClearCumEffect", InputActionType.Button);
            _clearAction.AddBinding("<XRController>{RightHand}/{Primary2DAxisClick}");
            _clearAction.AddBinding("<XRController>{RightHand}/thumbstickClicked");
            _clearAction.AddBinding("<XRController>{RightHand}/primary2DAxisClick");
            _clearAction.AddBinding("<Keyboard>/r");
            _clearAction.performed += OnClearInputPerformed;
        }

        private void OnClearInputPerformed(InputAction.CallbackContext ctx)
        {
            if (!isActiveAndEnabled)
                return;

            bool isKeyboardInput = ctx.control != null && ctx.control.device is Keyboard;
            if (ShouldBlockClearShortcutInput(isKeyboardInput))
                return;

            TriggerClear();
        }

        /// <summary>
        /// Guards clear-liquid shortcut inputs (VR Right Stick Click / PC R key) so they NEVER fire
        /// while the Settings menu is open (e.g. scrolling with VR right stick), during a scene blackout
        /// fade, or from PC keyboard while an OpenXR HMD is active.
        /// </summary>
        public bool ShouldBlockClearShortcutInput(bool isKeyboardInput, bool? vrActiveOverride = null)
        {
            ResolveReferencesIfNeeded();
            if (_cachedMenuInputPlace != null && _cachedMenuInputPlace.IsOpen)
                return true;
            if (_cachedSceneFader != null && _cachedSceneFader.IsFading)
                return true;
            bool vrActive = vrActiveOverride ?? XRSettings.isDeviceActive;
            if (vrActive && isKeyboardInput)
                return true;
            return false;
        }

        private void BindEvents()
        {
            if (_eventsBound)
                return;

            if (voiceController != null)
                voiceController.OnCumTriggered += HandleVoiceCumTriggered;
            if (appearanceController != null)
                appearanceController.OnBodyVariantChanged += HandleBodyVariantChanged;
            if (menuController != null)
                menuController.OnSceneChanged += HandleSceneChanged;
            _eventsBound = true;
        }

        private void UnbindEvents()
        {
            if (!_eventsBound)
                return;

            if (voiceController != null)
                voiceController.OnCumTriggered -= HandleVoiceCumTriggered;
            if (appearanceController != null)
                appearanceController.OnBodyVariantChanged -= HandleBodyVariantChanged;
            if (menuController != null)
                menuController.OnSceneChanged -= HandleSceneChanged;
            _eventsBound = false;
        }

        private void HandleSceneChanged(int newSceneIndex, SettingsUiSceneCatalog.SceneEntry sceneEntry)
        {
            _lastObservedSceneIndex = newSceneIndex;
            _boundPartnerRoot = null;
            _boundPartnerSmr = null;
            _partnerCollider.Clear();
            ResetImmediate();
        }

        private void HandleVoiceCumTriggered(bool isDoublePress)
        {
            TriggerCum();
        }

        private void HandleBodyVariantChanged(int variantIndex, MilltinaNoBraBodyShape newShape)
        {
            EnsureBoundToActiveSurfaces(forceRebind: true);
            ApplyCurrentPhaseVisuals(0f);
        }

        private int ResolveCurrentSceneIndex()
        {
            return menuController != null ? menuController.ActiveSceneIndex : SceneIndexLap;
        }

        private bool IsCumSuppressedInCurrentScene()
        {
            return ResolveCurrentSceneIndex() == SceneIndexNipple;
        }

        /// <summary>
        /// Fires 3 pulsating cohesive liquid spurts strictly along the live plug tip direction.
        /// Every stream node integrates under real gravity and physically attaches wherever it hits.
        /// </summary>
        public void TriggerCum()
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return;
            ResolveReferencesIfNeeded();
            if (!HasCompleteAssets)
                return;

            _lastObservedSceneIndex = ResolveCurrentSceneIndex();
            if (IsCumSuppressedInCurrentScene())
            {
                ResetImmediate();
                return;
            }

            bool alreadyAttached = _poolPhase == CumPhase.Stay || _poolPhase == CumPhase.Exec;
            EnsureBoundToActiveSurfaces(forceRebind: false);

            if (!alreadyAttached)
            {
                ClearAllLiquidState();
                _poolPhase = CumPhase.Exec;
                _poolTimeSec = 0f;
                _clearFade01 = 1f;
                _jetIsAdditive = false;
            }
            else
            {
                _clearFade01 = 1f;
                _jetIsAdditive = true;
            }

            _jetActive = true;
            _jetTimeSec = 0f;
            _jetEmitAccumSec = 0f;
            _jetWaveCounter++;
            _jetNodesEmittedThisWave = 0;
            _jetImpactCountThisWave = 0;
            _currentChainPulse = -1;
            _currentChainSeq = 0;
            _waveAxisDotSum = 0f;
            _waveAxisDotCount = 0;
            _hasCachedKneelRootTri = false;
            _cachedKneelRootMotionIdx = -1;
            _kneelWellUpStepIdx = 0;

            TriggerCount++;
            // Emit initial stream tip immediately so JetVisible is true right from trigger frame!
            ApplyCurrentPhaseVisuals(0f);
        }

        /// <summary>
        /// Immediately stops flying liquid stream and smoothly fades all attached liquid over 0.8s -> None.
        /// </summary>
        public bool TriggerClear()
        {
            if (!_jetActive && _poolPhase != CumPhase.Exec && _poolPhase != CumPhase.Stay)
                return false;

            _jetActive = false;
            _jetTimeSec = 0f;
            ClearJetState();
            LastJetAlpha = 0f;

            if (_poolPhase == CumPhase.Exec || _poolPhase == CumPhase.Stay)
            {
                _poolPhase = CumPhase.Clear;
                _poolTimeSec = 0f;
            }
            else
            {
                _poolPhase = CumPhase.None;
                _poolTimeSec = 0f;
            }

            ClearCount++;
            ApplyCurrentPhaseVisuals(0f);
            return true;
        }

        /// <summary>
        /// Immediately clears all flying stream and attached viscous liquid to None.
        /// </summary>
        public void ResetImmediate()
        {
            _jetActive = false;
            _jetIsAdditive = false;
            _jetTimeSec = 0f;
            _jetEmitAccumSec = 0f;
            _jetNodesEmittedThisWave = 0;
            _jetImpactCountThisWave = 0;
            _currentChainPulse = -1;
            _poolPhase = CumPhase.None;
            _poolTimeSec = 0f;
            _clearFade01 = 1f;
            LastJetAlpha = 0f;
            LastPoolAlpha = 0f;
            _framePlugSurfaceAvailable = false;
            _framePlugCapsuleValid = false;
            _framePlugUsingRealMesh = false;
            _frameKneelCleavageRootMode = false;
            _hasCachedKneelRootTri = false;
            _cachedKneelRootMotionIdx = -1;
            _kneelWellUpStepIdx = 0;
            LastNozzleUsedCleavageRootSpread = false;
            LastCleavageRootWorldPos = Vector3.zero;

            ClearAllLiquidState();
        }

        public void ResetTelemetryForTest()
        {
            TriggerCount = 0;
            ClearCount = 0;
            _jetLandedCount = 0;
            _waveAxisDotSum = 0f;
            _waveAxisDotCount = 0;
            _rngState = 0x51A7C3D9u;
            ResetImmediate();
        }

        /// <summary>
        /// Deterministic simulation step callable in PlayMode LateUpdate and headless/GPU batch tests.
        /// </summary>
        public void StepSimulation(float dt)
        {
            ResolveReferencesIfNeeded();
            if (!HasCompleteAssets)
                return;

            int currentScene = ResolveCurrentSceneIndex();
            if (_lastObservedSceneIndex >= 0 && currentScene != _lastObservedSceneIndex)
            {
                _lastObservedSceneIndex = currentScene;
                _boundPartnerRoot = null;
                _boundPartnerSmr = null;
                _partnerCollider.Clear();
                ResetImmediate();
                return;
            }
            _lastObservedSceneIndex = currentScene;

            if (IsCumSuppressedInCurrentScene())
            {
                if (IsVisible || JetVisible || PoolVisible)
                    ResetImmediate();
                return;
            }

            EnsureBoundToActiveSurfaces(forceRebind: false);

            if (!_jetActive && _poolPhase == CumPhase.None)
            {
                DisableAllRenderers();
                LastJetAlpha = 0f;
                LastPoolAlpha = 0f;
                return;
            }

            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);

            // 1. Advance Jet timer independently (2.42s)
            if (_jetActive)
            {
                _jetTimeSec += safeDt;
                float execDur = Mathf.Max(0.1f, ExecDurationSec);
                if (_jetTimeSec >= execDur)
                {
                    _jetActive = false;
                    _jetTimeSec = 0f;
                    ClearJetState();
                }
            }

            // 2. Advance Attached Pool lifecycle (Exec 2.42s -> Stay indefinite -> Clear 0.8s -> None)
            if (_poolPhase != CumPhase.None)
            {
                _poolTimeSec += safeDt;
                if (_poolPhase == CumPhase.Exec)
                {
                    float execDur = Mathf.Max(0.1f, ExecDurationSec);
                    if (_poolTimeSec >= execDur)
                    {
                        _poolPhase = CumPhase.Stay;
                        _poolTimeSec -= execDur;
                    }
                }
                else if (_poolPhase == CumPhase.Stay)
                {
                    float stayDur = Mathf.Max(0.1f, StayDurationSec);
                    if (_poolTimeSec > stayDur)
                        _poolTimeSec = stayDur;
                }
                else if (_poolPhase == CumPhase.Clear)
                {
                    float clearDur = Mathf.Max(0.05f, ClearDurationSec);
                    if (_poolTimeSec >= clearDur)
                    {
                        ResetImmediate();
                        return;
                    }
                    _clearFade01 = 1f - Mathf.SmoothStep(0f, 1f, _poolTimeSec / clearDur);
                }
            }

            ApplyCurrentPhaseVisuals(safeDt);
        }

        private void ApplyCurrentPhaseVisuals(float dt)
        {
            if (profile == null)
                return;

            EnsureRuntimeObjects();
            if (_blobsPs == null || _jetStreamRenderer == null || _jetSlugsPs == null)
                return;

            if (_poolPhase == CumPhase.None)
            {
                DisableAllRenderers();
                LastJetAlpha = 0f;
                LastPoolAlpha = 0f;
                return;
            }

            // 1. Update live plug pose & prepare bone skinning matrices + live GPU deformation on active SMRs.
            //    Collision bounding spheres update ONLY while _jetActive == true (zero Stay overhead!).
            UpdateLivePlugSurfaceState();
            bool needCollision = _jetActive && _poolPhase != CumPhase.Clear;
            _bodyCollider.BeginFrame(needCollision, _cachedGpzBridge);
            _faceCollider.BeginFrame(needCollision);
            if (_framePlugUsingRealMesh)
                _plugCollider.BeginFrame(needCollision);
            if (_partnerCollider.IsVisibleAndActive)
                _partnerCollider.BeginFrame(needCollision);

            // 2. Step True Plug-Axis Cohesive Liquid Stream (GPZ_JetStreamMesh + subtle break-off slugs)
            if (needCollision)
            {
                ComputeLiveJetNozzlePose(out Vector3 nozzlePosW, out Vector3 nozzleAxisW, out float nozzleSpeedMul);
                LastJetWorldPos = nozzlePosW;
                LastJetWorldForward = nozzleAxisW;

                if (_frameKneelCleavageRootMode && _frameCleavageRootHit.hit)
                    StepKneelCleavageWellUp(in _frameCleavageRootHit);

                EmitStreamNodesForCurrentPulse(dt, nozzlePosW, nozzleAxisW, nozzleSpeedMul);
                StepBallisticStreamNodes(dt);
                RebuildCohesiveStreamMeshAndSlugs();
                LastJetAlpha = (_activeJetStreamVertCount > 0 || _activeJetSlugCount > 0) ? 0.95f : 0f;
            }
            else
            {
                _frameKneelCleavageRootMode = false;
                if (_activeJetNodeCount > 0 || _activeJetStreamVertCount > 0 || _activeJetSlugCount > 0)
                    ClearJetState();
                LastJetAlpha = 0f;
            }

            // 3. Step Attached Cohesive Merged Puddles & Surface-Locked GPU-Deformation-Tracking 3D Drip Rivulets
            float globalAlpha = (_poolPhase == CumPhase.Clear) ? _clearFade01 : 1f;
            StepViscousBlobsAndTrails(dt, globalAlpha);

            // Zero shader skirt-tent levitation: every puddle & rivulet rides its exact live GPU-deformed triangle flush!
            _liquidMpb.SetVector(PropCumPlugPushId, Vector4.zero);
            _jetStreamRenderer.SetPropertyBlock(_liquidMpb);
            _jetSlugsPsRenderer.SetPropertyBlock(_liquidMpb);
            _blobsPsRenderer.SetPropertyBlock(_liquidMpb);
            if (_dripRivuletRenderer != null)
                _dripRivuletRenderer.SetPropertyBlock(_liquidMpb);

            LastPoolAlpha = _activeBlobCount > 0 ? Mathf.Clamp01(0.95f * globalAlpha) : 0f;
        }

        private void EmitStreamNodesForCurrentPulse(float dt, Vector3 nozzlePosW, Vector3 nozzleAxisW, float nozzleSpeedMul)
        {
            // Immediate first-frame burst pair when TriggerCum() fires (dt == 0) without blindly teleporting past skin!
            if (_jetNodesEmittedThisWave == 0)
            {
                _currentChainPulse = 0;
                _currentChainId = _jetWaveCounter * 8;
                _currentChainSeq = 0;
                EmitSingleStreamNode(0, 0.0f, nozzlePosW, nozzleAxisW, nozzleSpeedMul, preAdvanceSec: 0.004f);
                EmitSingleStreamNode(0, 0.02f, nozzlePosW, nozzleAxisW, nozzleSpeedMul, preAdvanceSec: 0f);
                return;
            }

            if (dt <= 1e-5f)
                return;

            int activePulse = -1;
            float pulseFrac = 0f;
            for (int p = 0; p < 3; p++)
            {
                if (_jetTimeSec >= PulseStartSec[p] && _jetTimeSec <= PulseEndSec[p])
                {
                    activePulse = p;
                    pulseFrac = Mathf.InverseLerp(PulseStartSec[p], PulseEndSec[p], _jetTimeSec);
                    break;
                }
            }

            if (activePulse < 0)
                return;

            if (activePulse != _currentChainPulse)
            {
                _currentChainPulse = activePulse;
                _currentChainId = _jetWaveCounter * 8 + activePulse;
                _currentChainSeq = 0;
            }

            // Dense continuous emission (every 8.0ms) so consecutive nodes link into ONE smooth cohesive 3D liquid rope!
            // In strictly gated Kneel M0/M1 well-up mode, scale emission interval (~1.45x) for ~half refined volume.
            float intervalSec = _jetIsAdditive
                ? (activePulse == 0 ? 0.0125f : (activePulse == 1 ? 0.0135f : 0.0155f))
                : (activePulse == 0 ? 0.0080f : (activePulse == 1 ? 0.0088f : 0.0100f));
            if (_frameKneelCleavageRootMode)
                intervalSec *= 1.30f;

            _jetEmitAccumSec += dt;
            int safety = 0;
            while (_jetEmitAccumSec >= intervalSec && safety < 6)
            {
                _jetEmitAccumSec -= intervalSec;
                EmitSingleStreamNode(activePulse, pulseFrac, nozzlePosW, nozzleAxisW, nozzleSpeedMul, preAdvanceSec: 0f);
                safety++;
            }
        }

        private void EmitSingleStreamNode(int pulseIndex, float pulseFrac, Vector3 nozzlePosW, Vector3 nozzleAxisW, float nozzleSpeedMul, float preAdvanceSec)
        {
            int slotIdx = -1;
            for (int i = 0; i < MaxStreamNodes; i++)
            {
                if (!_streamNodes[i].active)
                {
                    slotIdx = i;
                    break;
                }
            }
            if (slotIdx < 0)
            {
                // Recycle oldest already-landed or oldest flying node cleanly
                float bestAge = -1f;
                for (int i = 0; i < MaxStreamNodes; i++)
                {
                    float score = _streamNodes[i].age + (_streamNodes[i].hasHit ? 10f : 0f);
                    if (score > bestAge)
                    {
                        bestAge = score;
                        slotIdx = i;
                    }
                }
                if (slotIdx < 0) return;
            }

            // Build orthonormal basis strictly around the LIVE plug tip axis (NEVER forced upward!)
            Vector3 refUp = Mathf.Abs(nozzleAxisW.y) < 0.92f ? Vector3.up : Vector3.right;
            Vector3 perpA = Vector3.Cross(nozzleAxisW, refUp).normalized;
            Vector3 perpB = Vector3.Cross(nozzleAxisW, perpA).normalized;

            Vector3 emitDirW;
            float pulseSpeedScale = 1.0f;
            float kneelRadBoost = 1.0f;
            if (_frameKneelCleavageRootMode)
            {
                // Strictly gated Scene 0 (Kneel) M0/M1: well up closely from the top-visible cleavage root
                // (chest-side base of the upper cleavage V-groove) with a thick, low viscous surge that
                // crowns slightly above the cleavage mouth and spills directly onto BOTH upper inner breast slopes!
                Transform ch = _cachedSoftBody != null ? _cachedSoftBody.chestBone : null;
                Vector3 chFwd = (ch != null && ch.forward.sqrMagnitude > 1e-6f) ? ch.forward.normalized : Vector3.forward;
                Vector3 chRight = (ch != null && ch.right.sqrMagnitude > 1e-6f) ? ch.right.normalized : Vector3.right;
                // Strictly horizontal left/right & front/back axes perpendicular to world gravity so chest roll in M1
                // NEVER skews ballistic flight time or throws droplets asymmetrically onto one breast!
                Vector3 flatRight = chRight - Vector3.up * Vector3.Dot(chRight, Vector3.up);
                flatRight = flatRight.sqrMagnitude > 1e-4f ? flatRight.normalized : chRight;
                Vector3 flatFwd = chFwd - Vector3.up * Vector3.Dot(chFwd, Vector3.up);
                flatFwd = flatFwd.sqrMagnitude > 1e-4f ? flatFwd.normalized : chFwd;

                // Tight bubbling well-up that crowns ~2.0-2.8cm right over the cleavage root and pools symmetrically into
                // the base of the upper cleavage V-groove ("胸の谷間の付け根側に溜まっていく") instead of spreading forward!
                float latAmp = pulseIndex == 0 ? 0.30f : (pulseIndex == 1 ? 0.44f : 0.50f);
                float fwdBase = pulseIndex == 0 ? -0.10f : (pulseIndex == 1 ? -0.06f : -0.02f);
                pulseSpeedScale = pulseIndex == 0 ? 0.88f : (pulseIndex == 1 ? 1.00f : 1.14f);
                kneelRadBoost = 1.04f;
                preAdvanceSec = 0f;

                float sweepPhase = _currentChainSeq * 1.18f + pulseIndex * 1.5708f;
                float lat = Mathf.Sin(sweepPhase) * latAmp + (NextRand01() - 0.5f) * 0.03f;
                float upMin = pulseIndex == 0 ? 0.90f : (pulseIndex == 1 ? 0.86f : 0.82f);
                float upMax = pulseIndex == 0 ? 0.97f : (pulseIndex == 1 ? 0.94f : 0.91f);
                float upBias = Mathf.Lerp(upMin, upMax, 0.5f + 0.5f * Mathf.Cos(sweepPhase * 0.75f));
                float fwdBias = fwdBase + 0.04f * Mathf.Cos(sweepPhase * 0.95f);
                emitDirW = (flatRight * lat + Vector3.up * upBias + flatFwd * fwdBias).normalized;
            }
            else
            {
                // Smooth low-frequency organic nozzle sway (±2.3 deg max) so consecutive nodes trace ONE continuous sinuous rope
                // while remaining > 0.995 aligned with nozzleAxisW!
                float tWave = _jetTimeSec + pulseIndex * 1.37f;
                float swayA = (0.030f * Mathf.Sin(tWave * 8.8f) + 0.011f * Mathf.Sin(tWave * 21.5f)) + (NextRand01() - 0.5f) * 0.012f;
                float swayB = (0.025f * Mathf.Cos(tWave * 10.4f) + 0.009f * Mathf.Cos(tWave * 18.2f)) + (NextRand01() - 0.5f) * 0.012f;
                emitDirW = (nozzleAxisW + perpA * swayA + perpB * swayB).normalized;
            }

            LastJetEmitDirWorld = emitDirW;
            _waveAxisDotSum += Vector3.Dot(emitDirW, nozzleAxisW);
            _waveAxisDotCount++;

            // Bell-shaped viscous pressure envelope within each spurt:
            // Starts strong, peaks at 25% of pulse, smoothly eases to a slow viscous dribble at the tail!
            float pf = Mathf.Clamp01(pulseFrac);
            float bell = Mathf.Sin(Mathf.Pow(pf, 0.72f) * Mathf.PI);
            float pressureEnv = Mathf.Lerp(0.24f, 1.0f, bell);

            // Calibrated for ~half flight range (~6.5cm peak arc / ~14-18cm horizontal drop)
            float minSpd, maxSpd, baseRad;
            if (pulseIndex == 0)
            {
                minSpd = 0.34f; maxSpd = 0.94f; baseRad = 0.0044f;
            }
            else if (pulseIndex == 1)
            {
                minSpd = 0.24f; maxSpd = 0.72f; baseRad = 0.0038f;
            }
            else
            {
                // Pulse 3: softer viscous spurt whose tail gently slows to an ooze that naturally dribbles over the plug tip & nearby skin
                minSpd = 0.10f; maxSpd = 0.42f; baseRad = 0.0034f;
            }

            float speed = Mathf.Lerp(minSpd, maxSpd, pressureEnv) * jetSpeedMultiplier * nozzleSpeedMul * pulseSpeedScale;
            Vector3 vel0 = emitDirW * speed;
            Vector3 startPos = nozzlePosW + (perpA * (NextRand01() - 0.5f) + perpB * (NextRand01() - 0.5f)) * 0.0012f;
            Vector3 pos = startPos;
            Vector3 vel = vel0;
            if (preAdvanceSec > 0f)
            {
                Vector3 candidatePos = startPos + vel0 * preAdvanceSec + 0.5f * LiquidGravityW * (preAdvanceSec * preAdvanceSec);
                SurfaceHit earlyHit = TestBallisticSegmentCollision(startPos, candidatePos, baseRad, allowBodyAndPartner: true, allowPlug: false, checkBodyBackfaceEscape: false, out _);
                if (!earlyHit.hit)
                {
                    pos = candidatePos;
                    vel = vel0 + LiquidGravityW * preAdvanceSec;
                }
            }

            float pulseStr = pulseIndex == 0 ? 1.0f : (pulseIndex == 1 ? 0.78f : 0.56f);
            float nodeRad = baseRad * kneelRadBoost * Mathf.Lerp(0.68f, 1.16f, pressureEnv) * jetScaleMultiplier;

            _streamNodes[slotIdx] = new StreamNode
            {
                active = true,
                hasHit = false,
                chainId = _currentChainId,
                seqInChain = _currentChainSeq++,
                age = preAdvanceSec,
                hitHoldElapsed = 0f,
                radius = nodeRad,
                pulseStrength = pulseStr,
                spawnPosW = startPos,
                posW = pos,
                prevPosW = startPos,
                velW = vel,
                hitPosW = pos,
                spawnDripOnHit = (_jetNodesEmittedThisWave % (_jetIsAdditive ? 8 : 6)) == 2,
            };
            _jetNodesEmittedThisWave++;
        }

        private void StepBallisticStreamNodes(float dt)
        {
            float floorY = ComputeFloorCutoffY();
            int liveCount = 0;

            for (int i = 0; i < MaxStreamNodes; i++)
            {
                if (!_streamNodes[i].active)
                    continue;

                ref StreamNode nd = ref _streamNodes[i];

                if (nd.hasHit)
                {
                    // Pin landed stream tip briefly at the exact surface hit point so trailing rope pours cleanly into the puddle!
                    nd.hitHoldElapsed += dt;
                    if (nd.hitHoldElapsed >= 0.036f)
                    {
                        nd.active = false;
                        continue;
                    }
                    liveCount++;
                    continue;
                }

                if (dt > 1e-5f)
                {
                    nd.prevPosW = nd.posW;
                    // Symplectic ballistic integration under real gravity + gentle air drag
                    nd.velW += LiquidGravityW * dt;
                    nd.velW *= Mathf.Exp(-0.22f * dt);
                    nd.posW += nd.velW * dt;
                    nd.age += dt;

                    // Test collision from frame 0 on standard scenes.
                    // In strictly gated Kneel M0/M1 cleavage-root well-up mode, the nozzle sits flush inside the cleavage base (+10mm),
                    // so while rising upward out of the tight V-groove (vel.y > 0 and age < 0.14s), skip tight inner-wall snags
                    // so the surge cleanly crowns ~3-4cm out of the cleavage root and rains downward onto BOTH top-visible upper breast domes!
                    bool emergingFromKneelRoot = _frameKneelCleavageRootMode && nd.velW.y > 0.0f && nd.age < 0.14f;
                    bool allowBodyHit = !emergingFromKneelRoot;
                    bool returningToPlug = _framePlugCapsuleValid && Vector3.Dot(nd.velW, _framePlugAxis) <= 0.02f;
                    bool allowPlugHit = _framePlugSurfaceAvailable && (nd.age >= 0.030f || (nd.age >= 0.010f && returningToPlug));
                    bool checkEscape = nd.age >= 0.018f && (nd.posW - nd.spawnPosW).sqrMagnitude >= (0.022f * 0.022f);

                    SurfaceHit hit = TestBallisticSegmentCollision(
                        nd.prevPosW, nd.posW, nd.radius, allowBodyHit, allowPlugHit, checkEscape, out bool escapedBackface);
                    if (hit.hit)
                    {
                        DepositImpactLiquid(in nd, in hit);
                        nd.hasHit = true;
                        nd.hitHoldElapsed = 0f;
                        nd.posW = hit.posW + hit.nrmW * 0.0008f;
                        nd.hitPosW = nd.posW;
                        nd.velW = Vector3.zero;
                        _jetLandedCount++;
                        liveCount++;
                        continue;
                    }

                    if (escapedBackface)
                    {
                        // Node tunneled into Milltina's torso (e.g., during fast BPM chest motion) and attempted to exit her back!
                        // Snap cleanly onto the front surface it crossed from spawnPosW -> posW, or absorb so ZERO droplets ever hit her back.
                        SurfaceHit frontSnap = default;
                        if (_bodyCollider.RaycastSegment(nd.spawnPosW, nd.posW, Vector3.Distance(nd.spawnPosW, nd.posW), SurfaceKind.MilltinaBody, ref frontSnap))
                        {
                            DepositImpactLiquid(in nd, in frontSnap);
                            nd.hasHit = true;
                            nd.hitHoldElapsed = 0f;
                            nd.posW = frontSnap.posW + frontSnap.nrmW * 0.0008f;
                            nd.hitPosW = nd.posW;
                            nd.velW = Vector3.zero;
                            _jetLandedCount++;
                            liveCount++;
                        }
                        else
                        {
                            nd.active = false;
                        }
                        continue;
                    }

                    // Cleanly expire nodes that fall past floor/mattress or exceed lifetime (zero floating in open space!)
                    if (nd.age >= 1.35f || nd.posW.y < floorY)
                    {
                        nd.active = false;
                        continue;
                    }
                }

                liveCount++;
            }

            _activeJetNodeCount = liveCount;
        }

        private float ComputeFloorCutoffY()
        {
            float minY = transform.position.y;
            if (_boundCharacterRoot != null && _boundCharacterRoot.position.y < minY)
                minY = _boundCharacterRoot.position.y;
            if (_boundPartnerRoot != null && _boundPartnerRoot.position.y < minY)
                minY = _boundPartnerRoot.position.y;
            return minY - 0.15f;
        }

        private SurfaceHit TestBallisticSegmentCollision(
            Vector3 segStart,
            Vector3 segEnd,
            float streamRadius,
            bool allowBodyAndPartner,
            bool allowPlug,
            bool checkBodyBackfaceEscape,
            out bool bodyBackfaceEscaped)
        {
            SurfaceHit best = default;
            bodyBackfaceEscaped = false;
            float maxDist = Vector3.Distance(segStart, segEnd) + 0.002f;

            if (allowBodyAndPartner)
            {
                if (_bodyCollider.IsVisibleAndActive)
                    _bodyCollider.RaycastSegment(segStart, segEnd, maxDist, SurfaceKind.MilltinaBody, ref best, checkBodyBackfaceEscape, out bodyBackfaceEscaped);
                if (_faceCollider.IsVisibleAndActive)
                    _faceCollider.RaycastSegment(segStart, segEnd, best.hit ? best.dist : maxDist, SurfaceKind.MilltinaFace, ref best);
                if (_partnerCollider.IsVisibleAndActive)
                    _partnerCollider.RaycastSegment(segStart, segEnd, best.hit ? best.dist : maxDist, SurfaceKind.PartnerBody, ref best);
            }

            if (allowPlug)
            {
                if (_framePlugUsingRealMesh && _plugCollider.IsVisibleAndActive)
                {
                    _plugCollider.RaycastSegment(segStart, segEnd, best.hit ? best.dist : maxDist, SurfaceKind.LivePlug, ref best);
                }
                else if (_framePlugCapsuleValid)
                {
                    IntersectAnalyticPlugCapsule(segStart, segEnd, streamRadius, best.hit ? best.dist : maxDist, ref best);
                }
            }

            if (best.hit)
                bodyBackfaceEscaped = false;

            return best;
        }

        private void IntersectAnalyticPlugCapsule(
            Vector3 segStart,
            Vector3 segEnd,
            float streamRadius,
            float maxDist,
            ref SurfaceHit bestHit)
        {
            Vector3 segVec = segEnd - segStart;
            float segLen = segVec.magnitude;
            if (segLen < 1e-6f) return;

            float effRad = _framePlugRad + Mathf.Clamp(streamRadius * 0.65f, 0.001f, 0.004f);
            Vector3 pA = _framePlugBase + _framePlugAxis * _framePlugRad;
            Vector3 pB = _framePlugBase + _framePlugAxis * Mathf.Max(_framePlugRad, _framePlugLen - _framePlugRad);

            // Sample along the short 1-3cm segment (4 substeps) for fast, exact capsule entry test
            const int subSteps = 4;
            for (int s = 0; s <= subSteps; s++)
            {
                float f = (float)s / subSteps;
                float distAlongSeg = f * segLen;
                if (distAlongSeg > maxDist || (bestHit.hit && distAlongSeg >= bestHit.dist))
                    break;

                Vector3 p = segStart + segVec * f;
                float tCap = Mathf.Clamp(Vector3.Dot(p - pA, _framePlugAxis), 0f, Vector3.Distance(pA, pB));
                Vector3 q = pA + _framePlugAxis * tCap;
                Vector3 radVec = p - q;
                float radDist = radVec.magnitude;
                if (radDist <= effRad)
                {
                    Vector3 pOut = _framePlugOutBias - _framePlugAxis * Vector3.Dot(_framePlugOutBias, _framePlugAxis);
                    if (pOut.sqrMagnitude < 1e-5f)
                        pOut = Vector3.Cross(_framePlugAxis, Mathf.Abs(_framePlugAxis.y) < 0.9f ? Vector3.up : Vector3.right);
                    pOut.Normalize();
                    Vector3 pSide = Vector3.Cross(_framePlugAxis, pOut).normalized;

                    Vector3 surfNrm = radDist > 1e-5f ? (radVec / radDist) : pOut;
                    // Ignore exiting rays moving outward away from capsule tip
                    if (Vector3.Dot(segVec, surfNrm) > 0f && f < 0.01f)
                        continue;
                    Vector3 perpN = surfNrm - _framePlugAxis * Vector3.Dot(surfNrm, _framePlugAxis);
                    float phi = perpN.sqrMagnitude > 1e-6f
                        ? Mathf.Atan2(Vector3.Dot(perpN, pSide), Vector3.Dot(perpN, pOut))
                        : 0f;
                    float tAlong = Mathf.Clamp(Vector3.Dot(p - _framePlugBase, _framePlugAxis), _framePlugRad * 0.5f, _framePlugLen - 0.001f);

                    EvaluateAnalyticPlugPoint(phi, tAlong, out Vector3 exactPosW, out Vector3 exactNrmW);
                    bestHit.hit = true;
                    bestHit.surface = SurfaceKind.LivePlug;
                    bestHit.isAnalyticPlug = true;
                    bestHit.dist = distAlongSeg;
                    bestHit.posW = exactPosW;
                    bestHit.nrmW = exactNrmW;
                    bestHit.plugPhi = phi;
                    bestHit.plugTAlong = tAlong;
                    return;
                }
            }
        }

        private void RebuildCohesiveStreamMeshAndSlugs()
        {
            int vCount = 0;
            int tCount = 0;
            int slugCount = 0;

            // Collect unique active chainIds (typically 1..3 active spurts)
            int activeCount = 0;
            for (int i = 0; i < MaxStreamNodes; i++)
            {
                if (_streamNodes[i].active)
                    _chainOrderBuf[activeCount++] = i;
            }

            if (activeCount == 0)
            {
                _activeJetStreamVertCount = 0;
                _activeJetSlugCount = 0;
                _jetStreamMesh.Clear();
                _jetStreamRenderer.enabled = false;
                _jetSlugsPs.SetParticles(_jetSlugBuf, 0);
                _jetSlugsPsRenderer.enabled = false;
                return;
            }

            // Insertion sort small active buffer by (chainId, seqInChain) — O(N) nearly pre-sorted, ZERO GC!
            for (int i = 1; i < activeCount; i++)
            {
                int keyIdx = _chainOrderBuf[i];
                int keyChain = _streamNodes[keyIdx].chainId;
                int keySeq = _streamNodes[keyIdx].seqInChain;
                int j = i - 1;
                while (j >= 0)
                {
                    int curIdx = _chainOrderBuf[j];
                    int curChain = _streamNodes[curIdx].chainId;
                    if (curChain < keyChain || (curChain == keyChain && _streamNodes[curIdx].seqInChain <= keySeq))
                        break;
                    _chainOrderBuf[j + 1] = curIdx;
                    j--;
                }
                _chainOrderBuf[j + 1] = keyIdx;
            }

            // Split sorted nodes into continuous cohesive sub-ropes (break if stretched > 6.8cm or different spurt)
            int cursor = 0;
            while (cursor < activeCount)
            {
                int ropeLen = 0;
                int firstIdx = _chainOrderBuf[cursor++];
                _subRopeBuf[ropeLen++] = firstIdx;
                int chainId = _streamNodes[firstIdx].chainId;
                int prevSeq = _streamNodes[firstIdx].seqInChain;
                Vector3 prevPos = _streamNodes[firstIdx].posW;
                bool prevHit = _streamNodes[firstIdx].hasHit;

                while (cursor < activeCount)
                {
                    int candIdx = _chainOrderBuf[cursor];
                    ref StreamNode cand = ref _streamNodes[candIdx];
                    if (cand.chainId != chainId) break;
                    if (cand.seqInChain != prevSeq + 1) break;
                    if (prevHit && cand.hasHit) break;
                    float segDist = Vector3.Distance(prevPos, cand.posW);
                    if (segDist > 0.068f) break;

                    _subRopeBuf[ropeLen++] = candIdx;
                    prevSeq = cand.seqInChain;
                    prevPos = cand.posW;
                    prevHit = cand.hasHit;
                    cursor++;
                }

                if (ropeLen >= 2)
                {
                    AppendTubularStreamRope(_subRopeBuf, ropeLen, ref vCount, ref tCount);

                    // Add a subtle glossy leading teardrop head on fast-flying ropes for rich silhouette
                    ref StreamNode headNd = ref _streamNodes[_subRopeBuf[0]];
                    if (!headNd.hasHit && slugCount < MaxStreamNodes)
                    {
                        AddLeadingSlugParticle(in headNd, ref slugCount, sizeMul: 1.05f);
                    }
                }
                else
                {
                    // Isolated break-off droplet (stretched off main stream) -> glossy 3D teardrop slug
                    ref StreamNode solo = ref _streamNodes[_subRopeBuf[0]];
                    if (!solo.hasHit && slugCount < MaxStreamNodes)
                    {
                        AddLeadingSlugParticle(in solo, ref slugCount, sizeMul: 0.92f);
                    }
                }
            }

            _activeJetStreamVertCount = vCount;
            _activeJetSlugCount = slugCount;

            if (vCount > 0 && tCount > 0)
            {
                _jetStreamFilter.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                _jetStreamFilter.transform.localScale = Vector3.one;
                _jetStreamMesh.Clear();
                _jetStreamMesh.SetVertices(_streamVerts, 0, vCount);
                _jetStreamMesh.SetNormals(_streamNrms, 0, vCount);
                _jetStreamMesh.SetUVs(0, _streamUvs, 0, vCount);
                _jetStreamMesh.SetColors(_streamCols, 0, vCount);
                _jetStreamMesh.SetTriangles(_streamTris, 0, tCount, 0);
                _jetStreamMesh.RecalculateBounds();
                _jetStreamRenderer.enabled = true;
            }
            else
            {
                _jetStreamMesh.Clear();
                _jetStreamRenderer.enabled = false;
            }

            if (slugCount > 0)
                _jetSlugsPs.transform.position = _streamNodes[_chainOrderBuf[0]].posW;
            _jetSlugsPs.SetParticles(_jetSlugBuf, slugCount);
            _jetSlugsPsRenderer.enabled = slugCount > 0;
        }

        private void AddLeadingSlugParticle(in StreamNode nd, ref int slugCount, float sizeMul)
        {
            Vector3 velDir = nd.velW.sqrMagnitude > 1e-6f ? nd.velW.normalized : LastJetWorldForward;
            Vector3 upRef = Mathf.Abs(Vector3.Dot(velDir, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
            Quaternion rotW = Quaternion.LookRotation(velDir, upRef);
            float diam = nd.radius * 2.0f * sizeMul;
            float len = Mathf.Clamp(nd.velW.magnitude * 0.018f, diam * 1.4f, 0.028f) * sizeMul;

            _jetSlugBuf[slugCount++] = new ParticleSystem.Particle
            {
                position = nd.posW,
                velocity = Vector3.zero,
                rotation3D = rotW.eulerAngles,
                startSize3D = new Vector3(diam, diam, len),
                startColor = new Color32(252, 250, 248, 242),
                remainingLifetime = 99990f,
                startLifetime = 100000f,
                randomSeed = (uint)(80000 + nd.seqInChain + nd.chainId * 256),
            };
        }

        private void AppendTubularStreamRope(int[] nodeIndices, int count, ref int vCount, ref int tCount)
        {
            // Node 0 = oldest (leading head of spurt); Node count-1 = youngest (nozzle tail)
            // Build smooth 2x Catmull-Rom subdivided parallel-transport 8-sided cylinder with rounded
            // leading head cap & tapered tail cap so even short 4-8cm arcs look silky-smooth and cohesive!
            int bodyRings = count * 2 - 1;
            int totalRings = bodyRings + 2; // +1 rounded leading cap ring, +1 tapered trailing cap ring
            int neededVerts = totalRings * TubeSides + 2;
            int neededTris = ((totalRings - 1) * TubeSides * 2 + TubeSides * 2) * 3;
            if (vCount + neededVerts > MaxStreamVerts || tCount + neededTris > MaxStreamTris)
                return;

            // Compute initial tangent & orthonormal parallel-transport frame
            Vector3 t0 = _streamNodes[nodeIndices[0]].posW - _streamNodes[nodeIndices[1]].posW;
            if (t0.sqrMagnitude < 1e-8f) t0 = LastJetWorldForward;
            else t0.Normalize();

            Vector3 refV = Mathf.Abs(t0.y) < 0.9f ? Vector3.up : Vector3.right;
            Vector3 frameRight = Vector3.Cross(refV, t0).normalized;
            Vector3 frameUp = Vector3.Cross(t0, frameRight).normalized;
            Vector3 prevTan = t0;

            int ringIdx = 0;

            // 0. Leading hemispherical tip vertex + front shoulder cap ring
            ref StreamNode frontNd = ref _streamNodes[nodeIndices[0]];
            float frontRad = frontNd.radius * 1.12f;
            int frontTipVert = vCount++;
            _streamVerts[frontTipVert] = frontNd.posW + t0 * (frontRad * 1.15f);
            _streamNrms[frontTipVert] = t0;
            _streamUvs[frontTipVert] = new Vector2(0.5f, 0.96f);
            _streamCols[frontTipVert] = new Color32(252, 250, 248, 244);

            int firstRingStart = vCount;
            WriteTubeRing(frontNd.posW + t0 * (frontRad * 0.55f), t0, frameRight, frameUp, frontRad * 0.78f, 0.94f, 242, ref vCount);
            ringIdx++;

            // 1. Interior stream body rings with 2x Catmull-Rom smoothing + Plateau-Rayleigh bulge & stretch necking
            for (int r = 0; r < bodyRings; r++)
            {
                int k = r >> 1;
                bool isMid = (r & 1) == 1;

                Vector3 centerW;
                Vector3 tan;
                float localSegLen;
                float baseRadius;
                float seqPhase;
                byte alpha;

                if (!isMid)
                {
                    ref StreamNode nd = ref _streamNodes[nodeIndices[k]];
                    centerW = nd.posW;
                    baseRadius = nd.radius;
                    seqPhase = nd.seqInChain;
                    if (k == 0)
                    {
                        Vector3 d = _streamNodes[nodeIndices[0]].posW - _streamNodes[nodeIndices[1]].posW;
                        localSegLen = d.magnitude;
                        tan = localSegLen > 1e-6f ? (d / localSegLen) : prevTan;
                    }
                    else if (k == count - 1)
                    {
                        Vector3 d = _streamNodes[nodeIndices[k - 1]].posW - _streamNodes[nodeIndices[k]].posW;
                        localSegLen = d.magnitude;
                        tan = localSegLen > 1e-6f ? (d / localSegLen) : prevTan;
                    }
                    else
                    {
                        Vector3 dPrev = _streamNodes[nodeIndices[k - 1]].posW - nd.posW;
                        Vector3 dNext = nd.posW - _streamNodes[nodeIndices[k + 1]].posW;
                        localSegLen = 0.5f * (dPrev.magnitude + dNext.magnitude);
                        Vector3 dSum = dPrev + dNext;
                        tan = dSum.sqrMagnitude > 1e-8f ? dSum.normalized : prevTan;
                    }
                    alpha = nd.hasHit
                        ? (byte)Mathf.Clamp(Mathf.RoundToInt(242f * (1f - nd.hitHoldElapsed / 0.036f)), 60, 242)
                        : (byte)242;
                }
                else
                {
                    // Smooth Catmull-Rom midpoint between node k and node k+1
                    Vector3 p0 = _streamNodes[nodeIndices[Mathf.Max(0, k - 1)]].posW;
                    Vector3 p1 = _streamNodes[nodeIndices[k]].posW;
                    Vector3 p2 = _streamNodes[nodeIndices[k + 1]].posW;
                    Vector3 p3 = _streamNodes[nodeIndices[Mathf.Min(count - 1, k + 2)]].posW;
                    centerW = 0.5f * (p1 + p2) + 0.0625f * ((p1 - p0) + (p2 - p3));
                    Vector3 dSeg = p1 - p2;
                    localSegLen = dSeg.magnitude;
                    tan = localSegLen > 1e-6f ? (dSeg / localSegLen) : prevTan;

                    ref StreamNode nA = ref _streamNodes[nodeIndices[k]];
                    ref StreamNode nB = ref _streamNodes[nodeIndices[k + 1]];
                    baseRadius = 0.5f * (nA.radius + nB.radius);
                    seqPhase = nA.seqInChain + 0.5f;
                    alpha = (nA.hasHit || nB.hasHit) ? (byte)212 : (byte)242;
                }

                // Parallel-transport frame smoothly so the tube NEVER kinks or twists
                Quaternion transport = Quaternion.FromToRotation(prevTan, tan);
                frameRight = transport * frameRight;
                frameRight = frameRight - tan * Vector3.Dot(frameRight, tan);
                if (frameRight.sqrMagnitude < 1e-6f)
                    frameRight = Vector3.Cross(Mathf.Abs(tan.y) < 0.9f ? Vector3.up : Vector3.right, tan);
                frameRight.Normalize();
                frameUp = Vector3.Cross(tan, frameRight).normalized;
                prevTan = tan;

                float stretchNeck = Mathf.Clamp(0.015f / Mathf.Max(0.005f, localSegLen), 0.52f, 1.15f);
                float bulge = 1f + 0.14f * Mathf.Sin(seqPhase * 0.85f);
                float endTaper = (r == bodyRings - 1) ? 0.65f : 1.0f;
                float rad = Mathf.Clamp(baseRadius * stretchNeck * bulge * endTaper, 0.0015f, 0.0070f);

                WriteTubeRing(centerW, tan, frameRight, frameUp, rad, 0.93f, alpha, ref vCount);
                ringIdx++;
            }

            // 2. Trailing tapered tail ring + rear tip vertex
            ref StreamNode tailNd = ref _streamNodes[nodeIndices[count - 1]];
            float tailRad = tailNd.radius * 0.44f;
            WriteTubeRing(tailNd.posW - prevTan * (tailRad * 0.85f), prevTan, frameRight, frameUp, tailRad * 0.55f, 0.88f, 224, ref vCount);
            ringIdx++;

            int rearTipVert = vCount++;
            _streamVerts[rearTipVert] = tailNd.posW - prevTan * (tailRad * 1.55f);
            _streamNrms[rearTipVert] = -prevTan;
            _streamUvs[rearTipVert] = new Vector2(0.5f, 0.82f);
            _streamCols[rearTipVert] = new Color32(252, 250, 248, 200);

            // Connect leading cap fan
            for (int s = 0; s < TubeSides; s++)
            {
                int next = (s + 1) % TubeSides;
                _streamTris[tCount++] = frontTipVert;
                _streamTris[tCount++] = firstRingStart + next;
                _streamTris[tCount++] = firstRingStart + s;
            }

            // Connect tube body quads between consecutive rings
            for (int r = 0; r < ringIdx - 1; r++)
            {
                int rowA = firstRingStart + r * TubeSides;
                int rowB = firstRingStart + (r + 1) * TubeSides;
                for (int s = 0; s < TubeSides; s++)
                {
                    int next = (s + 1) % TubeSides;
                    int a0 = rowA + s;
                    int a1 = rowA + next;
                    int b0 = rowB + s;
                    int b1 = rowB + next;
                    _streamTris[tCount++] = a0; _streamTris[tCount++] = a1; _streamTris[tCount++] = b1;
                    _streamTris[tCount++] = a0; _streamTris[tCount++] = b1; _streamTris[tCount++] = b0;
                }
            }

            // Connect trailing cap fan
            int lastRingStart = firstRingStart + (ringIdx - 1) * TubeSides;
            for (int s = 0; s < TubeSides; s++)
            {
                int next = (s + 1) % TubeSides;
                _streamTris[tCount++] = rearTipVert;
                _streamTris[tCount++] = lastRingStart + s;
                _streamTris[tCount++] = lastRingStart + next;
            }
        }

        private void WriteTubeRing(
            Vector3 centerW,
            Vector3 tangentW,
            Vector3 rightW,
            Vector3 upW,
            float radius,
            float uvY,
            byte alpha,
            ref int vCount)
        {
            Color32 col = new Color32(252, 250, 248, alpha);
            for (int s = 0; s < TubeSides; s++)
            {
                float u01 = (float)s / TubeSides;
                float ang = u01 * Mathf.PI * 2f;
                Vector3 radial = rightW * Mathf.Cos(ang) + upW * Mathf.Sin(ang);
                _streamVerts[vCount] = centerW + radial * radius;
                _streamNrms[vCount] = radial;
                _streamUvs[vCount] = new Vector2(u01, uvY);
                _streamCols[vCount] = col;
                vCount++;
            }
        }

        private void DepositImpactLiquid(in StreamNode nd, in SurfaceHit hit)
        {
            _jetImpactCountThisWave++;

            // Project incoming stream velocity onto the struck skin tangent for realistic splash momentum
            Vector3 vTan = nd.velW - hit.nrmW * Vector3.Dot(nd.velW, hit.nrmW);
            Vector3 initTanVel = Vector3.ClampMagnitude(vTan * 0.055f, 0.032f);

            // Strictly gated Kneel M0/M1: dampen impact splash & gently settle inward toward the cleavage root base ("付け根側に溜まる")!
            if (_frameKneelCleavageRootMode && hit.surface == SurfaceKind.MilltinaBody)
            {
                Vector3 toRoot = _frameCleavageRootPosW - hit.posW;
                toRoot -= hit.nrmW * Vector3.Dot(toRoot, hit.nrmW);
                Vector3 inwardPull = toRoot.sqrMagnitude > 1e-6f ? toRoot.normalized * 0.006f : Vector3.zero;
                initTanVel = Vector3.ClampMagnitude(initTanVel * 0.28f + inwardPull, 0.014f);
            }

            bool isPlug = hit.surface == SurfaceKind.LivePlug;
            bool isKneelRoot = _frameKneelCleavageRootMode;
            float scaleMul = liquidScaleMultiplier * (isPlug ? 0.88f : (isKneelRoot ? 0.90f : 1.0f));

            // 1. Coalescence check: if hitting right on top of an existing Pool lobe on the same surface,
            //    swell & thicken that puddle smoothly so impacts fuse into ONE cohesive glossy pool!
            float mergeRadius = isPlug ? 0.0042f : (isKneelRoot ? 0.0048f : 0.0070f);
            int mergeIdx = -1;
            float nearestSq = mergeRadius * mergeRadius;
            for (int i = 0; i < MaxBlobs; i++)
            {
                if (!_blobs[i].active || _blobs[i].kind != BlobKind.Pool || _blobs[i].surface != hit.surface)
                    continue;
                float d2 = (_blobs[i].lastWorldPos - hit.posW).sqrMagnitude;
                if (d2 < nearestSq)
                {
                    nearestSq = d2;
                    mergeIdx = i;
                }
            }

            bool coalescedIntoExisting = false;
            if (mergeIdx >= 0)
            {
                ref ViscousBlob existing = ref _blobs[mergeIdx];
                float maxW = (isPlug ? 0.016f : (isKneelRoot ? 0.0215f : 0.0205f)) * liquidScaleMultiplier;
                float maxL = (isPlug ? 0.019f : (isKneelRoot ? 0.0240f : 0.0245f)) * liquidScaleMultiplier;
                float maxH = (isPlug ? 0.0024f : (isKneelRoot ? 0.0036f : 0.0029f)) * liquidScaleMultiplier;
                existing.baseWidth = Mathf.Min(maxW, existing.baseWidth + (isKneelRoot ? 0.0014f : 0.0015f) * scaleMul);
                existing.baseLength = Mathf.Min(maxL, existing.baseLength + (isKneelRoot ? 0.0015f : 0.0018f) * scaleMul);
                existing.baseHeight = Mathf.Min(maxH, existing.baseHeight + (isKneelRoot ? 0.00034f : 0.00024f) * scaleMul);
                existing.opacityMul = Mathf.Min(1.0f, existing.opacityMul + 0.06f);
                existing.tangentVelW += initTanVel * (isKneelRoot ? 0.12f : 0.25f);
                coalescedIntoExisting = true;
            }

            // 2. Spawn viscous DripHead rivulet on scheduled impacts (~every 6th impact -> 10-18 smooth thick rivulets!)
            bool spawnDripHere = isKneelRoot
                ? (nd.spawnDripOnHit && (_jetImpactCountThisWave % 2 == 0))
                : (nd.spawnDripOnHit || (_jetImpactCountThisWave % 7 == 3));
            if (spawnDripHere)
            {
                float w = Mathf.Lerp(0.0034f, 0.0050f, NextRand01()) * scaleMul;
                float h = Mathf.Lerp(0.0012f, 0.0019f, NextRand01()) * scaleMul;
                Vector3 downTan = Vector3.down - hit.nrmW * Vector3.Dot(Vector3.down, hit.nrmW);
                Vector3 startVel = isKneelRoot
                    ? (initTanVel * 0.35f + (downTan.sqrMagnitude > 1e-4f ? downTan.normalized * 0.004f : Vector3.zero))
                    : (initTanVel * 0.45f + (downTan.sqrMagnitude > 1e-4f ? downTan.normalized * 0.010f : Vector3.zero));

                int bIdx = AllocateBlob(new ViscousBlob
                {
                    active = true,
                    kind = BlobKind.DripHead,
                    surface = hit.surface,
                    isAnalyticPlug = hit.isAnalyticPlug,
                    triIdx = hit.triIdx,
                    b0 = hit.b0,
                    b1 = hit.b1,
                    b2 = hit.b2,
                    plugPhi = hit.plugPhi,
                    plugTAlong = hit.plugTAlong,
                    tangentVelW = startVel,
                    age = 0f,
                    bloomDur = Mathf.Lerp(0.12f, 0.22f, NextRand01()),
                    baseWidth = w,
                    baseLength = w * 1.65f,
                    baseHeight = h,
                    skinOffset = isPlug ? 0.00080f : 0.00090f,
                    yawOffsetDeg = 0f,
                    viscosityDrag = isKneelRoot ? Mathf.Lerp(7.5f, 10.5f, NextRand01()) : (isPlug ? Mathf.Lerp(4.2f, 6.2f, NextRand01()) : Mathf.Lerp(3.8f, 5.8f, NextRand01())),
                    gravityScale = (isKneelRoot ? Mathf.Lerp(0.055f, 0.095f, NextRand01()) : (isPlug ? Mathf.Lerp(0.11f, 0.19f, NextRand01()) : Mathf.Lerp(0.13f, 0.22f, NextRand01()))) * dripSpeedMultiplier,
                    meanderPhase = NextRand01() * 6.2831f,
                    meanderFreq = Mathf.Lerp(1.2f, 2.2f, NextRand01()),
                    dripBudgetSec = isKneelRoot ? Mathf.Lerp(1.6f, 2.5f, NextRand01()) : Mathf.Lerp(3.2f, 5.6f, NextRand01()),
                    travelMeters = 0f,
                    opacityMul = Mathf.Lerp(0.94f, 1.0f, NextRand01()),
                    rivuletIdx = -1,
                    lastWorldPos = hit.posW,
                    lastWorldNormal = hit.nrmW,
                });
                if (bIdx >= 0)
                    AttachDripRivulet(bIdx);
            }

            // 3. Primary cohesive flat-crowned puddle lobe right at the struck point (only when not absorbed into existing puddle)
            if (!coalescedIntoExisting)
            {
                float w = Mathf.Lerp(0.0074f, 0.0124f, NextRand01()) * scaleMul;
                float l = w * Mathf.Lerp(1.05f, 1.42f, NextRand01());
                float h = (isKneelRoot ? Mathf.Lerp(0.0016f, 0.0025f, NextRand01()) : Mathf.Lerp(0.0013f, 0.0021f, NextRand01())) * scaleMul;

                AllocateBlob(new ViscousBlob
                {
                    active = true,
                    kind = BlobKind.Pool,
                    surface = hit.surface,
                    isAnalyticPlug = hit.isAnalyticPlug,
                    triIdx = hit.triIdx,
                    b0 = hit.b0,
                    b1 = hit.b1,
                    b2 = hit.b2,
                    plugPhi = hit.plugPhi,
                    plugTAlong = hit.plugTAlong,
                    tangentVelW = initTanVel * (isKneelRoot ? 0.16f : 0.30f),
                    age = 0f,
                    bloomDur = Mathf.Lerp(0.16f, 0.28f, NextRand01()),
                    baseWidth = w,
                    baseLength = l,
                    baseHeight = h,
                    skinOffset = (isPlug ? 0.00065f : 0.00072f) + NextRand01() * 0.00025f,
                    yawOffsetDeg = NextRand01() * 360f,
                    viscosityDrag = isKneelRoot ? Mathf.Lerp(18.0f, 24.0f, NextRand01()) : Mathf.Lerp(13.0f, 18.0f, NextRand01()),
                    gravityScale = isKneelRoot ? Mathf.Lerp(0.005f, 0.012f, NextRand01()) : Mathf.Lerp(0.016f, 0.036f, NextRand01()),
                    meanderPhase = NextRand01() * 6.2831f,
                    meanderFreq = 1.0f,
                    dripBudgetSec = isKneelRoot ? Mathf.Lerp(0.7f, 1.3f, NextRand01()) : Mathf.Lerp(1.2f, 2.2f, NextRand01()),
                    travelMeters = 0f,
                    opacityMul = Mathf.Lerp(0.92f, 1.0f, NextRand01()),
                    rivuletIdx = -1,
                    lastWorldPos = hit.posW,
                    lastWorldNormal = hit.nrmW,
                });
            }

            // 4. Overlapping organic bridge lobe walked strictly along the actual curved skin!
            //    Always bridges fresh splashes on standard scenes; tighter inward root pooling in Kneel M0/M1 mode.
            bool spawnBridge = isKneelRoot
                ? (!coalescedIntoExisting && NextRand01() < 0.60f)
                : (!coalescedIntoExisting || NextRand01() < 0.32f);
            if (spawnBridge)
            {
                SpawnOffsetSurfaceLobe(
                    in hit,
                    offsetDistMeters: (isKneelRoot ? Mathf.Lerp(0.0028f, 0.0050f, NextRand01()) : Mathf.Lerp(0.0040f, 0.0072f, NextRand01())) * scaleMul,
                    isMicro: false,
                    scaleMul: scaleMul);
            }

            // Subtle glossy edge accent droplet (~16% of impacts on standard scenes, ~8% on Kneel M0/M1)
            float microChance = isKneelRoot ? 0.08f : 0.16f;
            if (!_jetIsAdditive && NextRand01() < microChance)
            {
                SpawnOffsetSurfaceLobe(
                    in hit,
                    offsetDistMeters: (isKneelRoot ? Mathf.Lerp(0.0045f, 0.0075f, NextRand01()) : Mathf.Lerp(0.0070f, 0.0115f, NextRand01())) * scaleMul,
                    isMicro: true,
                    scaleMul: scaleMul);
            }
        }

        private void SpawnOffsetSurfaceLobe(in SurfaceHit hit, float offsetDistMeters, bool isMicro, float scaleMul)
        {
            Vector3 refT = Mathf.Abs(hit.nrmW.y) < 0.9f ? Vector3.up : Vector3.right;
            Vector3 tA = Vector3.Cross(hit.nrmW, refT).normalized;
            Vector3 tB = Vector3.Cross(hit.nrmW, tA).normalized;
            float ang = NextRand01() * Mathf.PI * 2f;
            Vector3 dirTan = (tA * Mathf.Cos(ang) + tB * Mathf.Sin(ang));

            bool isKneelRootBody = _frameKneelCleavageRootMode && hit.surface == SurfaceKind.MilltinaBody;
            if (isKneelRootBody)
            {
                Vector3 toRoot = _frameCleavageRootPosW - hit.posW;
                toRoot -= hit.nrmW * Vector3.Dot(toRoot, hit.nrmW);
                if (toRoot.sqrMagnitude > 1e-6f)
                    dirTan = (dirTan * 0.55f + toRoot.normalized * 0.55f).normalized;
            }
            Vector3 deltaW = dirTan * offsetDistMeters;

            int triIdx = hit.triIdx;
            float b0 = hit.b0, b1 = hit.b1, b2 = hit.b2;
            float plugPhi = hit.plugPhi, plugT = hit.plugTAlong;
            Vector3 dummyVel = Vector3.zero;
            Vector3 finalPosW = hit.posW;
            Vector3 finalNrmW = hit.nrmW;

            if (hit.isAnalyticPlug)
            {
                WalkAnalyticPlugSurface(ref plugPhi, ref plugT, deltaW);
                EvaluateAnalyticPlugPoint(plugPhi, plugT, out finalPosW, out finalNrmW);
            }
            else
            {
                LiveSkinnedSurfaceCollider col = GetColliderForSurface(hit.surface);
                if (col == null || !col.IsVisibleAndActive) return;
                col.WalkSurface(ref triIdx, ref b0, ref b1, ref b2, ref dummyVel, deltaW, maxHops: 4);
                col.EvaluateTriangle(triIdx, b0, b1, b2, out finalPosW, out finalNrmW);
            }

            float w = (isMicro ? Mathf.Lerp(0.0026f, 0.0044f, NextRand01()) : Mathf.Lerp(0.0058f, 0.0100f, NextRand01())) * scaleMul;
            float h = w * (isMicro ? 0.34f : (isKneelRootBody ? Mathf.Lerp(0.22f, 0.29f, NextRand01()) : Mathf.Lerp(0.18f, 0.25f, NextRand01())));

            AllocateBlob(new ViscousBlob
            {
                active = true,
                kind = isMicro ? BlobKind.MicroDrop : BlobKind.Pool,
                surface = hit.surface,
                isAnalyticPlug = hit.isAnalyticPlug,
                triIdx = triIdx,
                b0 = b0,
                b1 = b1,
                b2 = b2,
                plugPhi = plugPhi,
                plugTAlong = plugT,
                tangentVelW = deltaW.normalized * (isKneelRootBody ? (isMicro ? 0.002f : 0.003f) : (isMicro ? 0.004f : 0.008f)),
                age = 0f,
                bloomDur = Mathf.Lerp(0.14f, 0.26f, NextRand01()),
                baseWidth = w,
                baseLength = w * Mathf.Lerp(1.02f, 1.38f, NextRand01()),
                baseHeight = h,
                skinOffset = (hit.surface == SurfaceKind.LivePlug ? 0.00060f : 0.00068f) + NextRand01() * 0.00022f,
                yawOffsetDeg = NextRand01() * 360f,
                viscosityDrag = isKneelRootBody ? (isMicro ? 24f : 20f) : (isMicro ? 22f : 15f),
                gravityScale = isKneelRootBody ? (isMicro ? 0.005f : 0.009f) : (isMicro ? 0.010f : 0.022f),
                meanderPhase = NextRand01() * 6.2831f,
                meanderFreq = 1.0f,
                dripBudgetSec = isKneelRootBody ? (isMicro ? 0.5f : 1.0f) : (isMicro ? 0.6f : 1.5f),
                travelMeters = 0f,
                opacityMul = Mathf.Lerp(0.88f, 0.99f, NextRand01()),
                rivuletIdx = -1,
                lastWorldPos = finalPosW,
                lastWorldNormal = finalNrmW,
            });
        }

        private void StepKneelCleavageWellUp(in SurfaceHit rootHit)
        {
            if (!_bodyCollider.IsVisibleAndActive || !rootHit.hit || _kneelWellUpStepIdx >= 10)
                return;

            // Staggered 1-blob-per-frame well-up schedule across the 3 pulses (0.00s -> 1.32s):
            // ZERO per-frame spike (at most 1 short WalkSurface per frame, 0 raycasts!) and ~half volume
            // while clearly bubbling up from the exact base of the upper cleavage V-groove ("上から見た胸の谷間の付け根")!
            float nextThresholdSec;
            switch (_kneelWellUpStepIdx)
            {
                case 0: nextThresholdSec = 0.00f; break;
                case 1: nextThresholdSec = 0.10f; break;
                case 2: nextThresholdSec = 0.20f; break;
                case 3: nextThresholdSec = 0.34f; break;
                case 4: nextThresholdSec = 0.48f; break;
                case 5: nextThresholdSec = 0.62f; break;
                case 6: nextThresholdSec = 0.74f; break;
                case 7: nextThresholdSec = 0.92f; break;
                case 8: nextThresholdSec = 1.12f; break;
                default: nextThresholdSec = 1.32f; break;
            }
            if (_jetTimeSec < nextThresholdSec)
                return;

            Transform ch = _cachedSoftBody != null ? _cachedSoftBody.chestBone : null;
            Vector3 chRight = (ch != null && ch.right.sqrMagnitude > 1e-6f) ? ch.right.normalized : Vector3.right;
            Vector3 chFwd = (ch != null && ch.forward.sqrMagnitude > 1e-6f) ? ch.forward.normalized : Vector3.forward;
            Vector3 midUp = Vector3.up - chRight * Vector3.Dot(Vector3.up, chRight);
            midUp = midUp.sqrMagnitude > 1e-4f ? midUp.normalized : Vector3.up;
            float scaleMul = liquidScaleMultiplier * 0.88f;

            int step = _kneelWellUpStepIdx++;
            switch (step)
            {
                case 0:
                    SpawnKneelWellUpPoolBlob(in rootHit, Vector3.zero, chFwd, 0.0132f * scaleMul, 0.0029f * scaleMul, 0.34f, 0.002f);
                    break;
                case 1:
                    SpawnKneelWellUpPoolBlob(in rootHit, -chFwd * 0.005f + midUp * 0.003f, chFwd, 0.0124f * scaleMul, 0.0027f * scaleMul, 0.36f, 0.002f);
                    break;
                case 2:
                    SpawnKneelWellUpPoolBlob(in rootHit, -chRight * 0.008f - chFwd * 0.002f + midUp * 0.003f, chFwd, 0.0114f * scaleMul, 0.0025f * scaleMul, 0.36f, 0.004f);
                    break;
                case 3:
                    SpawnKneelWellUpPoolBlob(in rootHit, chRight * 0.008f - chFwd * 0.002f + midUp * 0.003f, chFwd, 0.0114f * scaleMul, 0.0025f * scaleMul, 0.36f, 0.004f);
                    break;
                case 4:
                    SpawnKneelWellUpPoolBlob(in rootHit, -chRight * 0.013f - chFwd * 0.005f + midUp * 0.005f, chFwd, 0.0108f * scaleMul, 0.0024f * scaleMul, 0.38f, 0.005f);
                    break;
                case 5:
                    SpawnKneelWellUpPoolBlob(in rootHit, chRight * 0.013f - chFwd * 0.005f + midUp * 0.005f, chFwd, 0.0108f * scaleMul, 0.0024f * scaleMul, 0.38f, 0.005f);
                    break;
                case 6:
                    SpawnKneelWellUpPoolBlob(in rootHit, -chRight * 0.014f + chFwd * 0.003f + midUp * 0.004f, chFwd, 0.0104f * scaleMul, 0.0023f * scaleMul, 0.38f, 0.005f);
                    SpawnKneelWellUpDrip(in rootHit, chRight, chFwd, side: -1, scaleMul: scaleMul);
                    break;
                case 7:
                    SpawnKneelWellUpPoolBlob(in rootHit, chRight * 0.014f + chFwd * 0.003f + midUp * 0.004f, chFwd, 0.0104f * scaleMul, 0.0023f * scaleMul, 0.38f, 0.005f);
                    SpawnKneelWellUpDrip(in rootHit, chRight, chFwd, side: 1, scaleMul: scaleMul);
                    break;
                case 8:
                    SpawnKneelWellUpPoolBlob(in rootHit, -chRight * 0.022f - chFwd * 0.003f + midUp * 0.005f, chFwd, 0.0098f * scaleMul, 0.0022f * scaleMul, 0.40f, 0.004f);
                    break;
                default:
                    SpawnKneelWellUpPoolBlob(in rootHit, chRight * 0.022f - chFwd * 0.003f + midUp * 0.005f, chFwd, 0.0098f * scaleMul, 0.0022f * scaleMul, 0.40f, 0.004f);
                    break;
            }
        }

        private void SpawnKneelWellUpDrip(in SurfaceHit rootHit, Vector3 chRight, Vector3 chFwd, int side, float scaleMul)
        {
            int triIdx = rootHit.triIdx;
            float b0 = rootHit.b0, b1 = rootHit.b1, b2 = rootHit.b2;
            Vector3 stepOut = chRight * (side * 0.006f) - chFwd * 0.002f + Vector3.up * 0.003f;
            Vector3 dVel = (chRight * (side * 0.008f) - chFwd * 0.002f + Vector3.down * 0.004f);
            _bodyCollider.WalkSurface(ref triIdx, ref b0, ref b1, ref b2, ref dVel, stepOut, maxHops: 5);
            if (!_bodyCollider.EvaluateTriangle(triIdx, b0, b1, b2, out Vector3 pW, out Vector3 nW))
                return;

            float dw = 0.0044f * scaleMul;
            int bIdx = AllocateBlob(new ViscousBlob
            {
                active = true,
                kind = BlobKind.DripHead,
                surface = SurfaceKind.MilltinaBody,
                isAnalyticPlug = false,
                triIdx = triIdx,
                b0 = b0,
                b1 = b1,
                b2 = b2,
                tangentVelW = dVel,
                age = 0f,
                bloomDur = 0.24f,
                baseWidth = dw,
                baseLength = dw * 1.55f,
                baseHeight = 0.0019f * scaleMul,
                skinOffset = 0.00088f,
                yawOffsetDeg = 0f,
                viscosityDrag = 7.8f,
                gravityScale = 0.065f * dripSpeedMultiplier,
                meanderPhase = NextRand01() * 6.2831f,
                meanderFreq = 1.4f,
                dripBudgetSec = 2.2f,
                travelMeters = 0f,
                opacityMul = 0.98f,
                rivuletIdx = -1,
                lastWorldPos = pW,
                lastWorldNormal = nW,
            });
            if (bIdx >= 0)
                AttachDripRivulet(bIdx);
        }

        private void SpawnKneelWellUpPoolBlob(
            in SurfaceHit rootHit,
            Vector3 walkDeltaW,
            Vector3 chFwd,
            float width,
            float height,
            float bloomDurSec,
            float outwardSpeed)
        {
            int triIdx = rootHit.triIdx;
            float b0 = rootHit.b0, b1 = rootHit.b1, b2 = rootHit.b2;
            Vector3 vel = walkDeltaW.sqrMagnitude > 1e-6f ? walkDeltaW.normalized * outwardSpeed : Vector3.zero;
            if (walkDeltaW.sqrMagnitude > 1e-6f)
                _bodyCollider.WalkSurface(ref triIdx, ref b0, ref b1, ref b2, ref vel, walkDeltaW, maxHops: 6);

            if (!_bodyCollider.EvaluateTriangle(triIdx, b0, b1, b2, out Vector3 pW, out Vector3 nW))
                return;

            // Zero-raycast top-facing fallback: if surface walk dipped onto a steep side wall, pull halfway back toward the top-visible root!
            if (nW.y < 0.26f && walkDeltaW.sqrMagnitude > 1e-6f)
            {
                int fbTri = rootHit.triIdx;
                float fb0 = rootHit.b0, fb1 = rootHit.b1, fb2 = rootHit.b2;
                Vector3 fbVel = vel;
                _bodyCollider.WalkSurface(ref fbTri, ref fb0, ref fb1, ref fb2, ref fbVel, walkDeltaW * 0.45f + Vector3.up * 0.005f, maxHops: 4);
                if (_bodyCollider.EvaluateTriangle(fbTri, fb0, fb1, fb2, out Vector3 fpW, out Vector3 fnW) && fnW.y >= nW.y)
                {
                    triIdx = fbTri; b0 = fb0; b1 = fb1; b2 = fb2;
                    pW = fpW; nW = fnW; vel = fbVel;
                }
            }

            AllocateBlob(new ViscousBlob
            {
                active = true,
                kind = BlobKind.Pool,
                surface = SurfaceKind.MilltinaBody,
                isAnalyticPlug = false,
                triIdx = triIdx,
                b0 = b0,
                b1 = b1,
                b2 = b2,
                tangentVelW = vel,
                age = 0f,
                bloomDur = bloomDurSec * Mathf.Lerp(0.88f, 1.15f, NextRand01()),
                baseWidth = width,
                baseLength = width * Mathf.Lerp(1.06f, 1.26f, NextRand01()),
                baseHeight = height,
                skinOffset = 0.00078f + NextRand01() * 0.00018f,
                yawOffsetDeg = NextRand01() * 360f,
                viscosityDrag = 17.5f,
                gravityScale = 0.007f,
                meanderPhase = NextRand01() * 6.2831f,
                meanderFreq = 1.0f,
                dripBudgetSec = 1.2f,
                travelMeters = 0f,
                opacityMul = 0.99f,
                rivuletIdx = -1,
                lastWorldPos = pW,
                lastWorldNormal = nW,
            });
        }

        private bool IsKneelCleavageRootMotionActive()
        {
            if (ResolveCurrentSceneIndex() != SceneIndexKneel)
                return false;
            if (_cachedKneelCtrl == null || !_cachedKneelCtrl.KneelPartnerActive)
                return false;
            int mIdx = _cachedKneelCtrl.ActiveMotionIndex;
            return mIdx == 0 || mIdx == 1;
        }

        private void ComputeLiveJetNozzlePose(out Vector3 nozzlePosW, out Vector3 nozzleAxisW, out float nozzleSpeedMul)
        {
            nozzleSpeedMul = 1.0f;
            LastNozzleUsedBuriedGuard = false;
            LastNozzleUsedCleavageRootSpread = false;
            _frameKneelCleavageRootMode = false;
            _frameCleavageRootHit = default;
            Vector3 rawTipW;
            Vector3 rawAxisW;
            bool hasLivePlug = false;

            // 0. Strictly gated Scene 0 (Kneel) Motion 0 & Motion 1 Top-Visible Cleavage-Root Well-Up:
            //    Probes ONCE per ejaculation wave (5 short 22cm midline rays) and caches the exact skinned triangle
            //    (triIdx, b0, b1, b2) so every subsequent Exec frame tracks the live GPU-deformed cleavage root in O(1)
            //    with ZERO per-frame raycasts (eliminates frame hitching during Kneel M0/M1 ejaculation!).
            if (IsKneelCleavageRootMotionActive() && _bodyCollider.IsVisibleAndActive && _cachedSoftBody != null && _cachedSoftBody.chestBone != null)
            {
                Transform ch = _cachedSoftBody.chestBone;
                Vector3 chFwd = ch.forward.sqrMagnitude > 1e-6f ? ch.forward.normalized : Vector3.forward;
                Vector3 chUp = ch.up.sqrMagnitude > 1e-6f ? ch.up.normalized : Vector3.up;
                Vector3 chRight = ch.right.sqrMagnitude > 1e-6f ? ch.right.normalized : Vector3.right;
                // Midline-locked vertical axis (strictly orthogonal to chRight) so chest roll in M1 NEVER pulls the
                // cleavage-root probe off the centerline onto one breast!
                Vector3 midUp = Vector3.up - chRight * Vector3.Dot(Vector3.up, chRight);
                midUp = midUp.sqrMagnitude > 1e-4f ? midUp.normalized : chUp;
                int activeMotionIdx = _cachedKneelCtrl != null ? _cachedKneelCtrl.ActiveMotionIndex : -1;

                SurfaceHit bestRootHit = default;
                if (_hasCachedKneelRootTri && _cachedKneelRootMotionIdx == activeMotionIdx &&
                    _bodyCollider.EvaluateTriangle(_cachedKneelRootTriIdx, _cachedKneelRootB0, _cachedKneelRootB1, _cachedKneelRootB2, out Vector3 evalPosW, out Vector3 evalNrmW))
                {
                    bestRootHit = new SurfaceHit
                    {
                        hit = true,
                        surface = SurfaceKind.MilltinaBody,
                        isAnalyticPlug = false,
                        triIdx = _cachedKneelRootTriIdx,
                        b0 = _cachedKneelRootB0,
                        b1 = _cachedKneelRootB1,
                        b2 = _cachedKneelRootB2,
                        posW = evalPosW,
                        nrmW = evalNrmW
                    };
                }
                else
                {
                    Vector3 bMidRaw = (_cachedSoftBody.breastLeft != null && _cachedSoftBody.breastRight != null)
                        ? 0.5f * (_cachedSoftBody.breastLeft.position + _cachedSoftBody.breastRight.position)
                        : (ch.position + chFwd * 0.08f);
                    // Project strictly onto the rigid chest sagittal midline so asymmetric breast motion in M1
                    // never shifts the cleavage-root anchor laterally onto one moving breast!
                    Vector3 bMid = bMidRaw - chRight * Vector3.Dot(bMidRaw - ch.position, chRight);

                    // Steep overhead midline rays reaching cleanly down into the inner upper cleavage root pocket
                    // (strictly capped at dy <= 7.6cm so it stays inside the cleavage root, never climbing to collarbone!)
                    Vector3 downRayDir = (-midUp * 0.92f - chFwd * 0.39f).normalized;
                    Vector3 viewBackDir = -downRayDir;
                    float bestScore = float.MinValue;
                    for (int probe = 0; probe < 5; probe++)
                    {
                        float fOff = 0.046f + probe * 0.011f; // +4.6cm .. +9.0cm aimed directly at the inner upper cleavage root base
                        Vector3 aimPoint = bMid + chFwd * fOff + midUp * 0.044f;
                        Vector3 rayStart = aimPoint - downRayDir * 0.14f;
                        Vector3 rayEnd = aimPoint + downRayDir * 0.08f;
                        SurfaceHit cand = default;
                        if (_bodyCollider.RaycastSegment(rayStart, rayEnd, 0.22f, SurfaceKind.MilltinaBody, ref cand))
                        {
                            float dy = cand.posW.y - bMid.y;
                            float hitFwd = Vector3.Dot(cand.posW - bMid, chFwd);
                            float upDot = cand.nrmW.y;
                            float viewDot = Vector3.Dot(cand.nrmW, viewBackDir);
                            float fwdDot = Vector3.Dot(cand.nrmW, chFwd);
                            if (dy >= 0.024f && dy <= 0.076f && upDot >= 0.26f && viewDot >= 0.26f && fwdDot >= -0.10f)
                            {
                                float heightScore = 1.0f - Mathf.Abs(dy - 0.056f) / 0.036f;
                                float rootBaseScore = 1.0f - Mathf.Abs(hitFwd - 0.074f) / 0.036f;
                                float symScore = 1.0f - Mathf.Abs(Vector3.Dot(cand.nrmW, chRight));
                                float visScore = Mathf.Clamp01(upDot) * 1.15f + Mathf.Clamp01(viewDot) * 0.35f;
                                float score = heightScore * 0.90f + rootBaseScore * 1.75f + symScore * 1.15f + visScore;
                                if (score > bestScore)
                                {
                                    bestScore = score;
                                    bestRootHit = cand;
                                }
                            }
                        }
                    }

                    // Fallback horizontal upper-cleavage probe (at most 2 short rays if steep posture missed)
                    if (!bestRootHit.hit)
                    {
                        for (int probe = 0; probe < 2; probe++)
                        {
                            float yOff = 0.048f + probe * 0.018f;
                            Vector3 rayStart = bMid + chFwd * 0.22f + chUp * yOff;
                            Vector3 rayEnd = rayStart - chFwd * 0.24f;
                            SurfaceHit cand = default;
                            if (_bodyCollider.RaycastSegment(rayStart, rayEnd, 0.24f, SurfaceKind.MilltinaBody, ref cand) &&
                                Vector3.Dot(cand.nrmW, chFwd) > 0.05f)
                            {
                                bestRootHit = cand;
                                break;
                            }
                        }
                    }

                    if (bestRootHit.hit)
                    {
                        _hasCachedKneelRootTri = true;
                        _cachedKneelRootTriIdx = bestRootHit.triIdx;
                        _cachedKneelRootB0 = bestRootHit.b0;
                        _cachedKneelRootB1 = bestRootHit.b1;
                        _cachedKneelRootB2 = bestRootHit.b2;
                        _cachedKneelRootMotionIdx = activeMotionIdx;
                    }
                }

                if (bestRootHit.hit)
                {
                    _frameKneelCleavageRootMode = true;
                    _frameCleavageRootHit = bestRootHit;
                    _frameCleavageRootPosW = bestRootHit.posW;
                    _frameCleavageRootNrmW = bestRootHit.nrmW;
                    LastCleavageRootWorldPos = bestRootHit.posW;
                    LastNozzleUsedBuriedGuard = true;
                    LastNozzleUsedCleavageRootSpread = true;

                    // Emit symmetrically right at the cleavage root base (+9mm midline-up, -2mm rear — zero forward spill or lateral bias!)
                    nozzlePosW = bestRootHit.posW + midUp * 0.009f - chFwd * 0.002f;
                    nozzleAxisW = (midUp * 0.98f - chFwd * 0.16f).normalized;
                    nozzleSpeedMul = 0.74f;
                    return;
                }
            }

            // 1. Live visual plug (exact bent GST_HBC.003 -> GST_HBC.005 tip direction in ALL scenes!)
            if (_cachedPlugVisual != null && _cachedPlugVisual.IsPlugVisible)
            {
                Vector3 tipDir = _cachedPlugVisual.LastVisualTipDirectionWorld;
                if (tipDir.sqrMagnitude < 1e-4f)
                    tipDir = _cachedPlugVisual.LastVisualTipWorld - _cachedPlugVisual.LastVisualBaseWorld;
                if (tipDir.sqrMagnitude > 1e-4f)
                {
                    rawAxisW = tipDir.normalized;
                    rawTipW = _cachedPlugVisual.LastVisualTipWorld + rawAxisW * jetTipForwardOffsetMeters;
                    hasLivePlug = true;
                }
                else
                {
                    rawAxisW = Vector3.forward;
                    rawTipW = transform.position + Vector3.up;
                }
            }
            // 2. Live GPZOpenXRContactBridge plug pose (ALL scenes: Kneel, Lap, AllFours, Supine, XR hand plug)
            else if (_cachedGpzBridge != null && _cachedGpzBridge.HasLivePlugPose)
            {
                Vector3 ax = _cachedGpzBridge.LastPlugAxisWorld;
                rawAxisW = ax.sqrMagnitude > 1e-6f ? ax.normalized : Vector3.forward;
                rawTipW = _cachedGpzBridge.LastPlugTipWorld + rawAxisW * jetTipForwardOffsetMeters;
                hasLivePlug = true;
            }
            // 3. Explicit active worldPlugTransform (e.g. EditMode tests or custom XR plug object)
            else if (_cachedGpzBridge != null && _cachedGpzBridge.worldPlugTransform != null && _cachedGpzBridge.worldPlugTransform.gameObject.activeInHierarchy)
            {
                Transform pt = _cachedGpzBridge.worldPlugTransform;
                rawAxisW = pt.forward.sqrMagnitude > 1e-6f ? pt.forward.normalized : Vector3.forward;
                float pLen = _cachedGpzBridge.plugLengthMeters > 0.01f ? _cachedGpzBridge.plugLengthMeters : 0.135f;
                rawTipW = pt.position + rawAxisW * (pLen + jetTipForwardOffsetMeters);
                hasLivePlug = true;
            }
            // 4. No-plug fallback (only when no plug exists in scene at all): aim naturally toward upper cleavage
            else if (_cachedSoftBody != null && _cachedSoftBody.chestBone != null)
            {
                Transform ch = _cachedSoftBody.chestBone;
                Vector3 chestFwd = ch.forward.sqrMagnitude > 1e-6f ? ch.forward.normalized : Vector3.forward;
                Vector3 chestUp = ch.up.sqrMagnitude > 1e-6f ? ch.up.normalized : Vector3.up;
                Vector3 breastMidW = (_cachedSoftBody.breastLeft != null && _cachedSoftBody.breastRight != null)
                    ? 0.5f * (_cachedSoftBody.breastLeft.position + _cachedSoftBody.breastRight.position)
                    : ch.position + chestFwd * 0.08f;

                Vector3 tipW = breastMidW + chestFwd * 0.21f - chestUp * 0.02f;
                Vector3 targetAim = breastMidW + chestFwd * 0.06f + chestUp * 0.055f;
                nozzleAxisW = (targetAim - tipW).normalized;
                nozzlePosW = tipW;
                return;
            }
            else
            {
                nozzleAxisW = Vector3.forward;
                nozzlePosW = transform.position + Vector3.up;
                return;
            }

            // Anti-Torso-Penetration Guard (fixes Kneel M0/M1 where horizontal plug tip sits deep inside CPU sternum/ribcage):
            // If the live plug tip is physically buried inside Milltina_body and shooting forward along rawAxisW would tunnel
            // straight through her ribcage out her back, pull emission right outside the front chest/cleavage entry wall
            // and deflect organically along the front skin tangent so liquid splashes across her FRONT cleavage & breasts!
            if (hasLivePlug && _bodyCollider.IsVisibleAndActive)
            {
                Vector3 chFwd = (_cachedSoftBody != null && _cachedSoftBody.chestBone != null && _cachedSoftBody.chestBone.forward.sqrMagnitude > 1e-6f)
                    ? _cachedSoftBody.chestBone.forward.normalized
                    : Vector3.forward;
                if (_bodyCollider.DetectBuriedNozzleInsideTorso(rawTipW, rawAxisW, chFwd, out SurfaceHit frontEntry))
                {
                    LastNozzleUsedBuriedGuard = true;
                    Vector3 enterN = frontEntry.nrmW;
                    Vector3 skinTan = rawAxisW - enterN * Vector3.Dot(rawAxisW, enterN);
                    if (skinTan.sqrMagnitude < 1e-4f)
                        skinTan = Vector3.up - enterN * Vector3.Dot(Vector3.up, enterN);
                    skinTan = skinTan.sqrMagnitude > 1e-4f ? skinTan.normalized : Vector3.up;

                    // Start 2.2cm outside the struck front chest/cleavage wall and stream upward & into the front cleavage/upper chest
                    // so liquid visibly splashes across Milltina's FRONT breasts/chest & plug without penetrating to her back!
                    nozzlePosW = frontEntry.posW + enterN * 0.022f;
                    nozzleAxisW = (-enterN * 0.50f + skinTan * 0.86f).normalized;
                    nozzleSpeedMul = 0.82f;
                    return;
                }
            }

            nozzlePosW = rawTipW;
            nozzleAxisW = rawAxisW;
        }

        private int AllocateBlob(ViscousBlob blob)
        {
            for (int i = 0; i < MaxBlobs; i++)
            {
                if (!_blobs[i].active)
                {
                    _blobs[i] = blob;
                    return i;
                }
            }

            // Prefer recycling oldest MicroDrop, then oldest Pool (never evict active DripHeads unless full)
            int bestIdx = -1;
            float bestAge = -1f;
            for (int i = 0; i < MaxBlobs; i++)
            {
                if (_blobs[i].kind == BlobKind.MicroDrop && _blobs[i].age > bestAge)
                {
                    bestAge = _blobs[i].age;
                    bestIdx = i;
                }
            }
            if (bestIdx < 0)
            {
                for (int i = 0; i < MaxBlobs; i++)
                {
                    if (_blobs[i].kind == BlobKind.Pool && _blobs[i].age > bestAge)
                    {
                        bestAge = _blobs[i].age;
                        bestIdx = i;
                    }
                }
            }
            if (bestIdx < 0) bestIdx = 0;

            int oldRiv = _blobs[bestIdx].rivuletIdx;
            if (oldRiv >= 0 && oldRiv < MaxDripRivulets && _rivulets[oldRiv].ownerBlobIdx == bestIdx)
                _rivulets[oldRiv].ownerBlobIdx = -1;

            _blobs[bestIdx] = blob;
            return bestIdx;
        }

        private void AttachDripRivulet(int blobIndex)
        {
            ref ViscousBlob b = ref _blobs[blobIndex];
            if (!EvaluateBlobSurface(in b, out Vector3 pW, out Vector3 nW))
                return;

            int rIdx = -1;
            for (int r = 0; r < MaxDripRivulets; r++)
            {
                if (!_rivulets[r].active)
                {
                    rIdx = r;
                    break;
                }
            }
            if (rIdx < 0)
            {
                // Prefer recycling an already-detached rivulet
                for (int r = 0; r < MaxDripRivulets; r++)
                {
                    if (_rivulets[r].ownerBlobIdx < 0)
                    {
                        rIdx = r;
                        break;
                    }
                }
            }
            if (rIdx < 0)
            {
                rIdx = 0;
                int oldOwner = _rivulets[0].ownerBlobIdx;
                if (oldOwner >= 0 && oldOwner < MaxBlobs && _blobs[oldOwner].rivuletIdx == 0)
                    _blobs[oldOwner].rivuletIdx = -1;
            }

            _rivulets[rIdx] = new DripRivulet
            {
                active = true,
                ownerBlobIdx = blobIndex,
                surface = b.surface,
                isAnalyticPlug = b.isAnalyticPlug,
                anchorCount = 1,
                opacityMul = b.opacityMul,
                lastAnchorTravelMeters = b.travelMeters,
            };

            int baseIdx = rIdx * MaxAnchorsPerRivulet;
            _rivuletAnchors[baseIdx] = new RivuletAnchor
            {
                triIdx = b.triIdx,
                b0 = b.b0,
                b1 = b.b1,
                b2 = b.b2,
                plugPhi = b.plugPhi,
                plugTAlong = b.plugTAlong,
                width = Mathf.Clamp(b.baseWidth * 0.78f, 0.0024f, 0.0044f),
                height = Mathf.Clamp(b.baseHeight * 0.80f, 0.0009f, 0.0017f),
                skinOffset = b.skinOffset * 0.75f,
            };
            _rivuletRebuiltBasePos[baseIdx] = pW;

            b.rivuletIdx = rIdx;
            b.lastWorldPos = pW;
            b.lastWorldNormal = nW;
        }

        private void UpdateDripRivuletFromHead(ref ViscousBlob b)
        {
            int rIdx = b.rivuletIdx;
            if (rIdx < 0 || rIdx >= MaxDripRivulets || !_rivulets[rIdx].active)
                return;

            ref DripRivulet rv = ref _rivulets[rIdx];
            int baseIdx = rIdx * MaxAnchorsPerRivulet;
            float walkedSinceCommit = b.travelMeters - rv.lastAnchorTravelMeters;

            RivuletAnchor liveAnchor = new RivuletAnchor
            {
                triIdx = b.triIdx,
                b0 = b.b0,
                b1 = b.b1,
                b2 = b.b2,
                plugPhi = b.plugPhi,
                plugTAlong = b.plugTAlong,
                width = Mathf.Clamp(b.baseWidth * 0.78f, 0.0024f, 0.0044f),
                height = Mathf.Clamp(b.baseHeight * 0.80f, 0.0009f, 0.0017f),
                skinOffset = b.skinOffset * 0.75f,
            };

            if (rv.anchorCount == 1)
            {
                if (walkedSinceCommit >= 0.0012f)
                {
                    _rivuletAnchors[baseIdx + 1] = liveAnchor;
                    rv.anchorCount = 2;
                }
            }
            else
            {
                if (walkedSinceCommit >= 0.0032f && rv.anchorCount < MaxAnchorsPerRivulet)
                {
                    // Commit current head position as a permanent surface-locked anchor and open a fresh live tip anchor
                    _rivuletAnchors[baseIdx + rv.anchorCount - 1] = liveAnchor;
                    rv.lastAnchorTravelMeters = b.travelMeters;
                    _rivuletAnchors[baseIdx + rv.anchorCount] = liveAnchor;
                    rv.anchorCount++;
                }
                else
                {
                    // Keep the newest anchor smoothly joined to the live DripHead
                    _rivuletAnchors[baseIdx + rv.anchorCount - 1] = liveAnchor;
                }
            }
        }

        private bool EvaluateAnchorSurface(SurfaceKind surface, bool isAnalyticPlug, in RivuletAnchor anchor, out Vector3 posW, out Vector3 nrmW)
        {
            if (isAnalyticPlug)
            {
                if (!_framePlugCapsuleValid)
                {
                    posW = Vector3.zero; nrmW = Vector3.up;
                    return false;
                }
                EvaluateAnalyticPlugPoint(anchor.plugPhi, anchor.plugTAlong, out posW, out nrmW);
                return true;
            }

            LiveSkinnedSurfaceCollider col = GetColliderForSurface(surface);
            if (col == null)
            {
                posW = Vector3.zero; nrmW = Vector3.up;
                return false;
            }
            return col.EvaluateTriangle(anchor.triIdx, anchor.b0, anchor.b1, anchor.b2, out posW, out nrmW);
        }

        private LiveSkinnedSurfaceCollider GetColliderForSurface(SurfaceKind surface)
        {
            switch (surface)
            {
                case SurfaceKind.MilltinaBody: return _bodyCollider;
                case SurfaceKind.MilltinaFace: return _faceCollider;
                case SurfaceKind.LivePlug: return _plugCollider;
                case SurfaceKind.PartnerBody: return _partnerCollider;
                default: return null;
            }
        }

        private bool IsSurfaceCurrentlyVisible(SurfaceKind surface, bool isAnalyticPlug)
        {
            if (surface == SurfaceKind.LivePlug)
                return _framePlugSurfaceAvailable && (isAnalyticPlug ? _framePlugCapsuleValid : _plugCollider.IsVisibleAndActive);
            LiveSkinnedSurfaceCollider col = GetColliderForSurface(surface);
            return col != null && col.IsVisibleAndActive;
        }

        private bool EvaluateBlobSurface(in ViscousBlob b, out Vector3 posW, out Vector3 nrmW)
        {
            if (b.isAnalyticPlug)
            {
                if (!_framePlugCapsuleValid)
                {
                    posW = Vector3.zero; nrmW = Vector3.up;
                    return false;
                }
                EvaluateAnalyticPlugPoint(b.plugPhi, b.plugTAlong, out posW, out nrmW);
                return true;
            }

            LiveSkinnedSurfaceCollider col = GetColliderForSurface(b.surface);
            if (col == null)
            {
                posW = Vector3.zero; nrmW = Vector3.up;
                return false;
            }
            return col.EvaluateTriangle(b.triIdx, b.b0, b.b1, b.b2, out posW, out nrmW);
        }

        private void EvaluateAnalyticPlugPoint(float phi, float tAlong, out Vector3 posW, out Vector3 nrmW)
        {
            Vector3 pAxis = _framePlugAxis;
            Vector3 pOut = _framePlugOutBias - pAxis * Vector3.Dot(_framePlugOutBias, pAxis);
            if (pOut.sqrMagnitude < 1e-5f)
                pOut = Vector3.Cross(pAxis, Mathf.Abs(pAxis.y) < 0.9f ? Vector3.up : Vector3.right);
            pOut.Normalize();
            Vector3 pSide = Vector3.Cross(pAxis, pOut).normalized;

            float clampedT = Mathf.Clamp(tAlong, 0.008f, Mathf.Max(0.015f, _framePlugLen - 0.001f));
            float tipStart = Mathf.Max(0.008f, _framePlugLen - _framePlugRad);
            float capFrac = Mathf.Clamp01((clampedT - tipStart) / Mathf.Max(0.005f, _framePlugRad));
            float sinCap = Mathf.Sqrt(Mathf.Max(0.08f, 1f - capFrac * capFrac));
            float localRad = _framePlugRad * sinCap;

            Vector3 radDir = pOut * Mathf.Cos(phi) + pSide * Mathf.Sin(phi);
            posW = _framePlugBase + pAxis * clampedT + radDir * localRad;
            nrmW = (radDir * sinCap + pAxis * capFrac).normalized;
        }

        private float WalkAnalyticPlugSurface(ref float phi, ref float tAlong, Vector3 deltaW)
        {
            Vector3 pAxis = _framePlugAxis;
            Vector3 pOut = _framePlugOutBias - pAxis * Vector3.Dot(_framePlugOutBias, pAxis);
            if (pOut.sqrMagnitude < 1e-5f)
                pOut = Vector3.Cross(pAxis, Mathf.Abs(pAxis.y) < 0.9f ? Vector3.up : Vector3.right);
            pOut.Normalize();
            Vector3 pSide = Vector3.Cross(pAxis, pOut).normalized;

            Vector3 tanPhi = -pOut * Mathf.Sin(phi) + pSide * Mathf.Cos(phi);
            float dPhiM = Vector3.Dot(deltaW, tanPhi);
            float dTM = Vector3.Dot(deltaW, pAxis);

            float oldPhi = phi;
            float oldT = tAlong;
            phi += dPhiM / Mathf.Max(0.010f, _framePlugRad);
            tAlong = Mathf.Clamp(tAlong + dTM, 0.012f, Mathf.Max(0.018f, _framePlugLen - 0.002f));
            float movedPhi = Mathf.Abs(phi - oldPhi) * _framePlugRad;
            float movedT = Mathf.Abs(tAlong - oldT);
            return Mathf.Sqrt(movedPhi * movedPhi + movedT * movedT);
        }

        private void StepViscousBlobsAndTrails(float dt, float globalAlpha)
        {
            int count = 0;
            int bodyCount = 0;
            int faceCount = 0;
            int plugCount = 0;
            int partnerCount = 0;
            int dripHeadCount = 0;
            float travelSum = 0f;
            Vector3 centerSum = Vector3.zero;
            Vector3 milltinaSum = Vector3.zero;
            Vector3 partnerSum = Vector3.zero;
            Vector3 plugSum = Vector3.zero;

            for (int i = 0; i < MaxBlobs; i++)
            {
                if (!_blobs[i].active)
                    continue;

                ref ViscousBlob b = ref _blobs[i];
                if (!IsSurfaceCurrentlyVisible(b.surface, b.isAnalyticPlug))
                    continue;

                if (!EvaluateBlobSurface(in b, out Vector3 pW, out Vector3 nW))
                    continue;

                b.age += dt;

                if (dt > 1e-5f)
                {
                    float spent01 = Mathf.Clamp01(b.age / Mathf.Max(0.2f, b.dripBudgetSec));
                    // Surface-tension clinging on steep undersides (e.g. underside of breast/chin)
                    float undersideCling = nW.y < -0.45f ? Mathf.InverseLerp(-0.45f, -0.82f, nW.y) : 0f;
                    float effectiveDrag = Mathf.Lerp(b.viscosityDrag, b.viscosityDrag * 4.0f, spent01 * spent01) + undersideCling * 18.0f;
                    float gravDrive = b.gravityScale * (1f - 0.88f * spent01 * spent01) * (1f - undersideCling * 0.85f);

                    Vector3 gTan = Vector3.down - nW * Vector3.Dot(Vector3.down, nW);
                    if (gTan.sqrMagnitude < 0.03f && b.kind == BlobKind.DripHead)
                    {
                        // Gentle outward spread on horizontal upward surfaces (e.g. supine partner abdomen / breast crown)
                        Vector3 refT = Mathf.Abs(nW.z) < 0.9f ? Vector3.forward : Vector3.right;
                        Vector3 tA = Vector3.Cross(nW, refT).normalized;
                        Vector3 tB = Vector3.Cross(nW, tA).normalized;
                        gTan += (tA * Mathf.Cos(b.meanderPhase) + tB * Mathf.Sin(b.meanderPhase)) * 0.22f;
                    }

                    Vector3 accW = gTan * gravDrive;
                    if (b.kind == BlobKind.DripHead && spent01 < 0.92f && gTan.sqrMagnitude > 1e-4f)
                    {
                        Vector3 sideTan = Vector3.Cross(nW, gTan.normalized);
                        float meander = Mathf.Sin(b.age * b.meanderFreq + b.meanderPhase) * 0.018f * (1f - spent01);
                        accW += sideTan * meander;
                    }

                    float damp = Mathf.Exp(-effectiveDrag * dt);
                    b.tangentVelW = b.tangentVelW * damp + accW * dt;
                    b.tangentVelW -= nW * Vector3.Dot(b.tangentVelW, nW);

                    if (spent01 > 0.88f && b.tangentVelW.sqrMagnitude < 1e-7f)
                        b.tangentVelW = Vector3.zero;

                    Vector3 deltaW = b.tangentVelW * dt;
                    if (deltaW.sqrMagnitude > 1e-11f)
                    {
                        float stepM;
                        if (b.isAnalyticPlug)
                        {
                            stepM = WalkAnalyticPlugSurface(ref b.plugPhi, ref b.plugTAlong, deltaW);
                        }
                        else
                        {
                            LiveSkinnedSurfaceCollider col = GetColliderForSurface(b.surface);
                            stepM = col != null
                                ? col.WalkSurface(ref b.triIdx, ref b.b0, ref b.b1, ref b.b2, ref b.tangentVelW, deltaW, maxHops: 6)
                                : 0f;
                        }
                        b.travelMeters += stepM;
                        EvaluateBlobSurface(in b, out pW, out nW);
                        if (b.kind == BlobKind.DripHead && b.rivuletIdx >= 0 && stepM > 1e-6f)
                            UpdateDripRivuletFromHead(ref b);
                    }
                }

                b.lastWorldPos = pW;
                b.lastWorldNormal = nW;

                if (b.kind == BlobKind.DripHead)
                {
                    dripHeadCount++;
                    travelSum += b.travelMeters;
                }

                float bloomT = Mathf.Clamp01(b.age / Mathf.Max(0.05f, b.bloomDur));
                float bloomEase = 1f - Mathf.Pow(1f - bloomT, 3f);
                float scaleFactor = Mathf.Lerp(0.32f, 1.0f, bloomEase);
                float alphaIn = Mathf.Clamp01(b.age / 0.07f);

                Vector3 worldPos = pW + nW * b.skinOffset;
                centerSum += worldPos;
                if (b.surface == SurfaceKind.LivePlug)
                {
                    plugCount++;
                    plugSum += worldPos;
                }
                else if (b.surface == SurfaceKind.PartnerBody)
                {
                    partnerCount++;
                    partnerSum += worldPos;
                }
                else
                {
                    if (b.surface == SurfaceKind.MilltinaFace) faceCount++;
                    else bodyCount++;
                    milltinaSum += worldPos;
                }

                // Orient flat-crowned liquid puddle lobe strictly tangent to curved skin normal
                Vector3 flowDirW;
                float flowSpeed = b.tangentVelW.magnitude;
                if (b.kind == BlobKind.DripHead && flowSpeed > 0.0006f)
                {
                    flowDirW = b.tangentVelW / flowSpeed;
                }
                else if (b.kind == BlobKind.DripHead)
                {
                    Vector3 downTan = Vector3.down - nW * Vector3.Dot(Vector3.down, nW);
                    flowDirW = downTan.sqrMagnitude > 1e-4f ? downTan.normalized : Vector3.Cross(nW, Mathf.Abs(nW.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                }
                else
                {
                    Vector3 refTan = Mathf.Abs(nW.y) < 0.9f ? Vector3.up : Vector3.forward;
                    refTan = (refTan - nW * Vector3.Dot(refTan, nW)).normalized;
                    flowDirW = (Quaternion.AngleAxis(b.yawOffsetDeg, nW) * refTan).normalized;
                }

                flowDirW = flowDirW - nW * Vector3.Dot(flowDirW, nW);
                if (flowDirW.sqrMagnitude < 1e-6f)
                {
                    Vector3 fb = Mathf.Abs(Vector3.Dot(nW, Vector3.up)) < 0.9f ? Vector3.up : Vector3.right;
                    flowDirW = Vector3.Cross(fb, nW);
                }
                flowDirW.Normalize();
                Quaternion rotW = Quaternion.LookRotation(flowDirW, nW);

                float stretchZ = b.kind == BlobKind.DripHead ? (1f + Mathf.Clamp(flowSpeed * 14f, 0f, 0.55f)) : 1f;
                Vector3 size3D = new Vector3(
                    b.baseWidth * scaleFactor,
                    b.baseHeight * Mathf.Lerp(0.45f, 1.0f, bloomEase),
                    b.baseLength * scaleFactor * stretchZ);

                byte alphaByte = (byte)Mathf.Clamp(Mathf.RoundToInt(248f * b.opacityMul * alphaIn * globalAlpha), 0, 255);
                _blobParticleBuf[count++] = new ParticleSystem.Particle
                {
                    position = worldPos,
                    velocity = Vector3.zero,
                    rotation3D = rotW.eulerAngles,
                    startSize3D = size3D,
                    startColor = new Color32(252, 250, 248, alphaByte),
                    remainingLifetime = 99990f,
                    startLifetime = 100000f,
                    randomSeed = (uint)(i + 1),
                };
            }

            _activeBlobCount = count;
            _activeMilltinaBodyBlobCount = bodyCount;
            _activeMilltinaFaceBlobCount = faceCount;
            _activePlugBlobCount = plugCount;
            _activePartnerBlobCount = partnerCount;
            _meanDripTravelMeters = dripHeadCount > 0 ? (travelSum / dripHeadCount) : 0f;
            if (count > 0) _activeLiquidCenterWorld = centerSum / count;
            if (bodyCount + faceCount > 0) _activeMilltinaLiquidCenterWorld = milltinaSum / (bodyCount + faceCount);
            if (partnerCount > 0) _activePartnerLiquidCenterWorld = partnerSum / partnerCount;
            if (plugCount > 0) _activePlugLiquidCenterWorld = plugSum / plugCount;

            if (count > 0)
                _blobsPs.transform.position = _activeLiquidCenterWorld;
            _blobsPs.SetParticles(_blobParticleBuf, count);
            _blobsPsRenderer.enabled = count > 0 && globalAlpha > 0.004f;

            RebuildSurfaceLockedDripRivulets(globalAlpha);
        }

        private void RebuildSurfaceLockedDripRivulets(float globalAlpha)
        {
            if (_dripRivuletMesh == null || _dripRivuletRenderer == null || _dripRivuletFilter == null)
                return;

            if (globalAlpha <= 0.004f)
            {
                _activeDripTrailCount = 0;
                _activeRivuletVertCount = 0;
                _dripRivuletMesh.Clear();
                _dripRivuletRenderer.enabled = false;
                return;
            }

            int vCount = 0;
            int tCount = 0;
            int liveRivulets = 0;

            for (int r = 0; r < MaxDripRivulets; r++)
            {
                ref DripRivulet rv = ref _rivulets[r];
                if (!rv.active || rv.anchorCount < 2)
                    continue;
                if (!IsSurfaceCurrentlyVisible(rv.surface, rv.isAnalyticPlug))
                    continue;

                int baseIdx = r * MaxAnchorsPerRivulet;
                int rawCnt = rv.anchorCount;
                int validCnt = 0;
                for (int a = 0; a < rawCnt; a++)
                {
                    ref RivuletAnchor anc = ref _rivuletAnchors[baseIdx + a];
                    if (!EvaluateAnchorSurface(rv.surface, rv.isAnalyticPlug, in anc, out Vector3 pW, out Vector3 nW))
                        continue;

                    _rivuletRebuiltBasePos[baseIdx + a] = pW;
                    _rivTmpPos[validCnt] = pW;
                    _rivTmpNrm[validCnt] = nW;
                    _rivTmpW[validCnt] = anc.width;
                    _rivTmpH[validCnt] = anc.height;
                    _rivTmpOff[validCnt] = anc.skinOffset;
                    validCnt++;
                }

                if (validCnt < 2)
                    continue;

                int neededVerts = validCnt * RivuletArcSegs;
                int neededTris = (validCnt - 1) * (RivuletArcSegs - 1) * 6;
                if (vCount + neededVerts > MaxRivuletVerts || tCount + neededTris > MaxRivuletTris)
                    break;

                liveRivulets++;
                int firstRingVert = vCount;
                byte alphaByte = (byte)Mathf.Clamp(Mathf.RoundToInt(242f * rv.opacityMul * globalAlpha), 0, 255);
                Color32 col = new Color32(252, 250, 248, alphaByte);

                Vector3 prevTan = Vector3.down;
                for (int k = 0; k < validCnt; k++)
                {
                    Vector3 pos = _rivTmpPos[k];
                    Vector3 nrm = _rivTmpNrm[k];

                    Vector3 tan;
                    if (k == 0) tan = _rivTmpPos[1] - pos;
                    else if (k == validCnt - 1) tan = pos - _rivTmpPos[k - 1];
                    else tan = _rivTmpPos[k + 1] - _rivTmpPos[k - 1];

                    tan -= nrm * Vector3.Dot(tan, nrm);
                    if (tan.sqrMagnitude < 1e-10f)
                    {
                        tan = prevTan - nrm * Vector3.Dot(prevTan, nrm);
                        if (tan.sqrMagnitude < 1e-10f)
                        {
                            Vector3 fb = Mathf.Abs(nrm.y) < 0.9f ? Vector3.up : Vector3.right;
                            tan = Vector3.Cross(fb, nrm);
                        }
                    }
                    tan.Normalize();
                    prevTan = tan;

                    Vector3 side = Vector3.Cross(nrm, tan);
                    if (side.sqrMagnitude < 1e-10f)
                        side = Vector3.Cross(nrm, Mathf.Abs(nrm.y) < 0.9f ? Vector3.up : Vector3.right);
                    side.Normalize();

                    float uLen = (float)k / (validCnt - 1);
                    float originEase = Mathf.SmoothStep(0.42f, 1.0f, Mathf.Clamp01(uLen * 3.5f));
                    float wobble = 1.0f + 0.10f * Mathf.Sin(k * 1.45f + r * 0.93f);
                    float halfW = _rivTmpW[k] * 0.5f * originEase * wobble;
                    float crownH = _rivTmpH[k] * Mathf.Lerp(0.48f, 1.0f, originEase);
                    float baseLift = _rivTmpOff[k];
                    float endUvMul = (k == 0) ? 0.52f : 1.0f;

                    for (int s = 0; s < RivuletArcSegs; s++)
                    {
                        float c = RivArcCos[s];
                        float sn = RivArcSin[s];
                        float lift = (s == 0 || s == RivuletArcSegs - 1) ? (baseLift * 0.25f) : (baseLift + crownH * sn);
                        Vector3 vPos = pos + side * (halfW * c) + nrm * lift;
                        Vector3 vNrm = side * (c * 0.72f) + nrm * Mathf.Max(0.28f, sn);
                        if (vNrm.sqrMagnitude > 1e-8f) vNrm.Normalize();
                        else vNrm = nrm;

                        _rivuletVerts[vCount] = vPos;
                        _rivuletNrms[vCount] = vNrm;
                        _rivuletUvs[vCount] = new Vector2(uLen, RivArcUvY[s] * endUvMul);
                        _rivuletCols[vCount] = col;
                        vCount++;
                    }
                }

                for (int k = 0; k < validCnt - 1; k++)
                {
                    int rowA = firstRingVert + k * RivuletArcSegs;
                    int rowB = firstRingVert + (k + 1) * RivuletArcSegs;
                    for (int s = 0; s < RivuletArcSegs - 1; s++)
                    {
                        int a0 = rowA + s;
                        int a1 = rowA + s + 1;
                        int b0 = rowB + s;
                        int b1 = rowB + s + 1;
                        _rivuletTris[tCount++] = a0; _rivuletTris[tCount++] = a1; _rivuletTris[tCount++] = b1;
                        _rivuletTris[tCount++] = a0; _rivuletTris[tCount++] = b1; _rivuletTris[tCount++] = b0;
                    }
                }
            }

            _activeDripTrailCount = liveRivulets;
            _activeRivuletVertCount = vCount;

            if (vCount > 0 && tCount > 0)
            {
                _dripRivuletFilter.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                _dripRivuletFilter.transform.localScale = Vector3.one;
                _dripRivuletMesh.Clear();
                _dripRivuletMesh.SetVertices(_rivuletVerts, 0, vCount);
                _dripRivuletMesh.SetNormals(_rivuletNrms, 0, vCount);
                _dripRivuletMesh.SetUVs(0, _rivuletUvs, 0, vCount);
                _dripRivuletMesh.SetColors(_rivuletCols, 0, vCount);
                _dripRivuletMesh.SetTriangles(_rivuletTris, 0, tCount, 0);
                _dripRivuletMesh.RecalculateBounds();
                _dripRivuletRenderer.enabled = true;
            }
            else
            {
                _dripRivuletMesh.Clear();
                _dripRivuletRenderer.enabled = false;
            }
        }

        private void UpdateLivePlugSurfaceState()
        {
            _framePlugCapsuleValid = false;
            _framePlugSurfaceAvailable = false;
            _framePlugUsingRealMesh = false;

            bool hasVisualCtrl = _cachedPlugVisual != null;
            bool visualVisible = hasVisualCtrl && _cachedPlugVisual.IsPlugVisible;
            SkinnedMeshRenderer plugSmr = visualVisible ? _cachedPlugVisual.ActivePlugPrimarySmr : null;

            if (plugSmr != null)
            {
                if (_boundPlugSmr != plugSmr || !_plugCollider.isBound)
                {
                    if (_plugCollider.Bind(plugSmr, forceRebuildTopology: false, trackBlendShapeChanges: false))
                        _boundPlugSmr = plugSmr;
                }
                if (_plugCollider.IsVisibleAndActive)
                    _framePlugUsingRealMesh = true;
            }
            else if (!visualVisible && hasVisualCtrl)
            {
                _boundPlugSmr = null;
                _plugCollider.smr = null;
            }

            Vector3 pBase = Vector3.zero, pAxis = Vector3.forward;
            float pLen = 0.135f, pRad = minVisualPlugRadiusMeters;
            bool hasLiveVisualPose = visualVisible
                && Vector3.Distance(_cachedPlugVisual.LastVisualBaseWorld, _cachedPlugVisual.LastVisualTipWorld) > 0.04f;

            if (_cachedGpzBridge != null && _cachedGpzBridge.HasLivePlugPose)
            {
                bool isNip = _cachedGpzBridge.activeSocketMode == CleavageSocketMode.NippleLeft ||
                             _cachedGpzBridge.activeSocketMode == CleavageSocketMode.NippleRight;
                pRad = Mathf.Max(minVisualPlugRadiusMeters, isNip ? _cachedGpzBridge.nipplePlugRadiusMeters : _cachedGpzBridge.plugRadiusMeters);

                if (hasLiveVisualPose)
                {
                    pBase = _cachedPlugVisual.LastVisualBaseWorld;
                    Vector3 seg = _cachedPlugVisual.LastVisualTipWorld - pBase;
                    pLen = seg.magnitude;
                    pAxis = _cachedPlugVisual.LastVisualTipDirectionWorld.sqrMagnitude > 1e-4f
                        ? _cachedPlugVisual.LastVisualTipDirectionWorld.normalized
                        : seg.normalized;
                }
                else
                {
                    pBase = _cachedGpzBridge.LastPlugBaseWorld;
                    pAxis = _cachedGpzBridge.LastPlugAxisWorld;
                    pLen = Vector3.Distance(pBase, _cachedGpzBridge.LastPlugTipWorld);
                }
                _framePlugCapsuleValid = pLen > 0.03f;
            }
            else if (hasLiveVisualPose)
            {
                pBase = _cachedPlugVisual.LastVisualBaseWorld;
                Vector3 seg = _cachedPlugVisual.LastVisualTipWorld - pBase;
                pLen = seg.magnitude;
                pAxis = _cachedPlugVisual.LastVisualTipDirectionWorld.sqrMagnitude > 1e-4f
                    ? _cachedPlugVisual.LastVisualTipDirectionWorld.normalized
                    : seg.normalized;
                pRad = minVisualPlugRadiusMeters;
                _framePlugCapsuleValid = pLen > 0.03f;
            }
            else if (_cachedGpzBridge != null && _cachedGpzBridge.worldPlugTransform != null && _cachedGpzBridge.worldPlugTransform.gameObject.activeInHierarchy)
            {
                Transform pt = _cachedGpzBridge.worldPlugTransform;
                pBase = pt.position;
                pAxis = pt.forward.sqrMagnitude > 1e-6f ? pt.forward.normalized : Vector3.forward;
                pLen = Mathf.Max(0.04f, _cachedGpzBridge.plugLengthMeters);
                pRad = Mathf.Max(minVisualPlugRadiusMeters, _cachedGpzBridge.plugRadiusMeters);
                _framePlugCapsuleValid = true;
            }

            if (_framePlugCapsuleValid)
            {
                if (pAxis.sqrMagnitude < 1e-6f) pAxis = Vector3.forward;
                else pAxis.Normalize();

                Vector3 outBias;
                if (visualVisible && _cachedPlugVisual.LastDorsalUpWorld.sqrMagnitude > 1e-4f)
                    outBias = _cachedPlugVisual.LastDorsalUpWorld.normalized;
                else if (_cachedSoftBody != null && _cachedSoftBody.chestBone != null && _cachedSoftBody.chestBone.forward.sqrMagnitude > 1e-6f)
                    outBias = _cachedSoftBody.chestBone.forward.normalized;
                else
                    outBias = Vector3.up;

                _framePlugBase = pBase;
                _framePlugAxis = pAxis;
                _framePlugLen = Mathf.Max(0.04f, pLen);
                _framePlugRad = pRad;
                _framePlugOutBias = outBias;
            }

            bool explicitlyHiddenByVisualCtrl = hasVisualCtrl && !visualVisible && (_cachedGpzBridge == null || _cachedGpzBridge.worldPlugTransform == null);
            _framePlugSurfaceAvailable = _framePlugUsingRealMesh || (!explicitlyHiddenByVisualCtrl && _framePlugCapsuleValid);
        }

        private void ClearJetState()
        {
            for (int i = 0; i < MaxStreamNodes; i++) _streamNodes[i].active = false;
            _activeJetNodeCount = 0;
            _activeJetSlugCount = 0;
            _activeJetStreamVertCount = 0;
            if (_jetStreamMesh != null) _jetStreamMesh.Clear();
            if (_jetStreamRenderer != null) _jetStreamRenderer.enabled = false;
            if (_jetSlugsPs != null) { _jetSlugsPs.Clear(true); _jetSlugsPs.Play(false); _jetSlugsPs.Pause(false); }
            if (_jetSlugsPsRenderer != null) _jetSlugsPsRenderer.enabled = false;
        }

        private void ClearAllLiquidState()
        {
            ClearJetState();
            for (int i = 0; i < MaxBlobs; i++) _blobs[i].active = false;
            for (int r = 0; r < MaxDripRivulets; r++)
            {
                _rivulets[r].active = false;
                _rivulets[r].ownerBlobIdx = -1;
                _rivulets[r].anchorCount = 0;
            }
            _activeBlobCount = 0;
            _activeMilltinaBodyBlobCount = 0;
            _activeMilltinaFaceBlobCount = 0;
            _activePlugBlobCount = 0;
            _activePartnerBlobCount = 0;
            _activeDripTrailCount = 0;
            _activeRivuletVertCount = 0;
            _meanDripTravelMeters = 0f;

            if (_blobsPs != null) { _blobsPs.Clear(true); _blobsPs.Play(false); _blobsPs.Pause(false); }
            if (_dripRivuletMesh != null) _dripRivuletMesh.Clear();
            DisableAllRenderers();
        }

        private void DisableAllRenderers()
        {
            if (_jetStreamRenderer != null) _jetStreamRenderer.enabled = false;
            if (_jetSlugsPsRenderer != null) _jetSlugsPsRenderer.enabled = false;
            if (_blobsPsRenderer != null) _blobsPsRenderer.enabled = false;
            if (_dripRivuletRenderer != null) _dripRivuletRenderer.enabled = false;
        }

        private float NextRand01()
        {
            uint x = _rngState;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _rngState = x != 0u ? x : 0x51A7C3D9u;
            return (_rngState & 0x00FFFFFFu) / 16777216f;
        }

        private void EnsureBoundToActiveSurfaces(bool forceRebind)
        {
            Transform activeCharRoot = ResolveActiveCharacterRoot(out GPZOpenXRContactBridge gpz, out SoftBodyBreastController sb);
            _cachedGpzBridge = gpz;
            _cachedSoftBody = sb;
            if (_cachedPlugVisual == null || !_cachedPlugVisual.gameObject.activeInHierarchy)
            {
                _cachedPlugVisual = activeCharRoot != null
                    ? (activeCharRoot.GetComponent<RuntimePlugVisualController>() ?? activeCharRoot.GetComponentInChildren<RuntimePlugVisualController>(true))
                    : null;
                if (_cachedPlugVisual == null)
                    _cachedPlugVisual = FindFirstObjectByType<RuntimePlugVisualController>(FindObjectsInactive.Exclude);
            }
            if (_cachedKneelCtrl == null || !_cachedKneelCtrl.gameObject.activeInHierarchy ||
                (activeCharRoot != null && _cachedKneelCtrl.transform != activeCharRoot && !_cachedKneelCtrl.transform.IsChildOf(activeCharRoot)))
            {
                _cachedKneelCtrl = activeCharRoot != null
                    ? (activeCharRoot.GetComponent<KneelUprightPartnerController>() ?? activeCharRoot.GetComponentInChildren<KneelUprightPartnerController>(true))
                    : null;
            }

            EnsureRuntimeObjects();

            MilltinaNoBraBodyShape activeShape = sb != null ? sb.bodyShape : MilltinaNoBraBodyShape.NoBra_Big100_Cow100;
            bool charChanged = forceRebind || _boundCharacterRoot != activeCharRoot || _boundBodyShape != activeShape || !_bodyCollider.isBound;
            if (charChanged && activeCharRoot != null)
            {
                bool variantChangedWhileActive = _bodyCollider.isBound && _activeBlobCount > 0 && _boundBodyShape != activeShape;
                SkinnedMeshRenderer bodySmr = FindMilltinaBodySmr(activeCharRoot, gpz);
                SkinnedMeshRenderer faceSmr = FindMilltinaFaceSmr(activeCharRoot);

                _bodyCollider.Bind(bodySmr, forceRebuildTopology: _boundCharacterRoot != activeCharRoot, trackBlendShapeChanges: true);
                _faceCollider.Bind(faceSmr, forceRebuildTopology: _boundCharacterRoot != activeCharRoot, trackBlendShapeChanges: false);

                _boundCharacterRoot = activeCharRoot;
                _boundBodyShape = activeShape;

                // Validate existing Milltina blobs & surface-locked rivulets on character/variant swap!
                if (variantChangedWhileActive)
                {
                    _bodyCollider.BeginFrame(false, _cachedGpzBridge);
                    _faceCollider.BeginFrame(false);
                    for (int i = 0; i < MaxBlobs; i++)
                    {
                        if (!_blobs[i].active) continue;
                        if (_blobs[i].surface == SurfaceKind.MilltinaBody || _blobs[i].surface == SurfaceKind.MilltinaFace)
                        {
                            LiveSkinnedSurfaceCollider col = GetColliderForSurface(_blobs[i].surface);
                            if (col == null || !col.isBound || _blobs[i].triIdx >= col.triCount)
                            {
                                _blobs[i].active = false;
                            }
                        }
                    }
                    for (int r = 0; r < MaxDripRivulets; r++)
                    {
                        if (!_rivulets[r].active) continue;
                        if (_rivulets[r].surface == SurfaceKind.MilltinaBody || _rivulets[r].surface == SurfaceKind.MilltinaFace)
                        {
                            LiveSkinnedSurfaceCollider col = GetColliderForSurface(_rivulets[r].surface);
                            if (col == null || !col.isBound)
                            {
                                _rivulets[r].active = false;
                                continue;
                            }
                            int baseIdx = r * MaxAnchorsPerRivulet;
                            for (int a = 0; a < _rivulets[r].anchorCount; a++)
                            {
                                if (_rivuletAnchors[baseIdx + a].triIdx >= col.triCount)
                                {
                                    _rivulets[r].active = false;
                                    break;
                                }
                            }
                        }
                    }
                }
            }

            // Discover & bind active Partner body SMR across ALL scenes (whenever a partner is present!)
            // Use forceRebuildTopology: false so spawning another partner instance with the same sharedMesh rebinds in ~0.01ms!
            Transform partnerRoot = ResolveActivePartnerRoot(activeCharRoot);
            if (partnerRoot != _boundPartnerRoot || (partnerRoot != null && (!_partnerCollider.isBound || _partnerCollider.smr == null)))
            {
                _boundPartnerRoot = partnerRoot;
                _boundPartnerSmr = partnerRoot != null ? FindPrimaryBodySmr(partnerRoot) : null;
                if (_boundPartnerSmr != null)
                    _partnerCollider.Bind(_boundPartnerSmr, forceRebuildTopology: false, trackBlendShapeChanges: false);
                else
                    _partnerCollider.smr = null;
            }
        }

        private static SkinnedMeshRenderer FindMilltinaBodySmr(Transform root, GPZOpenXRContactBridge gpz)
        {
            if (gpz != null && gpz.bodySkinnedMesh != null && gpz.bodySkinnedMesh.sharedMesh != null)
                return gpz.bodySkinnedMesh;
            if (root == null) return null;
            SkinnedMeshRenderer fallback = null;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.sharedMesh == null) continue;
                if (string.Equals(smr.name, "Milltina_body", StringComparison.OrdinalIgnoreCase))
                    return smr;
                if (fallback == null || smr.sharedMesh.vertexCount > fallback.sharedMesh.vertexCount)
                    fallback = smr;
            }
            return fallback;
        }

        private static SkinnedMeshRenderer FindMilltinaFaceSmr(Transform root)
        {
            if (root == null) return null;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.sharedMesh == null) continue;
                if (string.Equals(smr.name, "Milltina_face", StringComparison.OrdinalIgnoreCase))
                    return smr;
            }
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.sharedMesh == null) continue;
                string n = smr.name;
                if (n.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    n.IndexOf("alpha", StringComparison.OrdinalIgnoreCase) < 0 &&
                    n.IndexOf("lash", StringComparison.OrdinalIgnoreCase) < 0)
                    return smr;
            }
            return null;
        }

        private static SkinnedMeshRenderer FindPrimaryBodySmr(Transform root)
        {
            if (root == null) return null;
            SkinnedMeshRenderer best = null;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.sharedMesh == null) continue;
                if (best == null || smr.sharedMesh.vertexCount > best.sharedMesh.vertexCount)
                    best = smr;
            }
            return best;
        }

        private Transform ResolveActivePartnerRoot(Transform activeCharRoot)
        {
            // 1. Direct query via RuntimePlugVisualController (knows all 6 partner controllers in PlayMode!)
            if (_cachedPlugVisual != null && _cachedPlugVisual.LastActivePartnerInstance != null && _cachedPlugVisual.LastActivePartnerInstance.activeInHierarchy)
                return _cachedPlugVisual.LastActivePartnerInstance.transform;

            // 2. Fallback scan across partner controllers on active character
            if (activeCharRoot != null)
            {
                var af = activeCharRoot.GetComponent<AllFoursUpperBodyPostureController>() ?? activeCharRoot.GetComponentInChildren<AllFoursUpperBodyPostureController>(true);
                if (af != null && af.ActivePartnerInstance != null && af.ActivePartnerInstance.activeInHierarchy) return af.ActivePartnerInstance.transform;

                var sz = activeCharRoot.GetComponent<SeizaSupinePartnerController>() ?? activeCharRoot.GetComponentInChildren<SeizaSupinePartnerController>(true);
                if (sz != null && sz.ActivePartnerInstance != null && sz.ActivePartnerInstance.activeInHierarchy) return sz.ActivePartnerInstance.transform;

                var su = activeCharRoot.GetComponent<SupineStraddlePartnerController>() ?? activeCharRoot.GetComponentInChildren<SupineStraddlePartnerController>(true);
                if (su != null && su.ActivePartnerInstance != null && su.ActivePartnerInstance.activeInHierarchy) return su.ActivePartnerInstance.transform;

                var ku = activeCharRoot.GetComponent<KneelUprightPartnerController>() ?? activeCharRoot.GetComponentInChildren<KneelUprightPartnerController>(true);
                if (ku != null && ku.ActivePartnerInstance != null && ku.ActivePartnerInstance.activeInHierarchy) return ku.ActivePartnerInstance.transform;

                var k2 = activeCharRoot.GetComponent<Kneel02PartnerController>() ?? activeCharRoot.GetComponentInChildren<Kneel02PartnerController>(true);
                if (k2 != null && k2.ActivePartnerInstance != null && k2.ActivePartnerInstance.activeInHierarchy) return k2.ActivePartnerInstance.transform;

                var fl = activeCharRoot.GetComponent<ForearmLegGrabPartnerController>() ?? activeCharRoot.GetComponentInChildren<ForearmLegGrabPartnerController>(true);
                if (fl != null && fl.ActivePartnerInstance != null && fl.ActivePartnerInstance.activeInHierarchy) return fl.ActivePartnerInstance.transform;
            }

            // 3. Scene-level fallback (e.g., EditMode temporary partner instance in tests)
            foreach (var anim in FindObjectsByType<Animator>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (anim == null || !anim.isHuman) continue;
                if (activeCharRoot != null && (anim.transform == activeCharRoot || anim.transform.IsChildOf(activeCharRoot)))
                    continue;
                string n = anim.gameObject.name;
                if (n.IndexOf("Superhero", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Partner", StringComparison.OrdinalIgnoreCase) >= 0)
                    return anim.transform;
            }

            return null;
        }

        private void EnsureRuntimeObjects()
        {
            if (_liquidMpb == null) _liquidMpb = new MaterialPropertyBlock();

            if (_runtimeRoot != null)
                return;

            _runtimeRoot = new GameObject("GPZ_CumEffectRuntime");
            _runtimeRoot.hideFlags = HideFlags.DontSave;
            _runtimeRoot.transform.SetParent(transform, false);
            _runtimeRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            _runtimeRoot.transform.localScale = Vector3.one;

            // 1. GPZ_JetStreamMesh (Dynamic continuous 8-sided 3D tubular liquid stream rope, world space)
            var streamGo = new GameObject("GPZ_JetStreamMesh");
            streamGo.transform.SetParent(_runtimeRoot.transform, false);
            streamGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            streamGo.transform.localScale = Vector3.one;
            _jetStreamMesh = new Mesh { name = "GPZ_JetStreamDynamicMesh", hideFlags = HideFlags.DontSave };
            _jetStreamMesh.MarkDynamic();
            _jetStreamFilter = streamGo.AddComponent<MeshFilter>();
            _jetStreamFilter.sharedMesh = _jetStreamMesh;
            _jetStreamRenderer = streamGo.AddComponent<MeshRenderer>();
            _jetStreamRenderer.sharedMaterial = profile != null ? profile.particleLiquidMaterial : null;
            _jetStreamRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _jetStreamRenderer.receiveShadows = false;
            _jetStreamRenderer.enabled = false;

            // 2. GPZ_ViscousJet_PS (Glossy leading head / break-off teardrop droplets accenting the cohesive stream)
            var jetSlugsGo = new GameObject("GPZ_ViscousJet_PS");
            jetSlugsGo.transform.SetParent(_runtimeRoot.transform, false);
            _jetSlugsPs = jetSlugsGo.AddComponent<ParticleSystem>();
            ConfigureManualMeshParticleSystem(
                _jetSlugsPs,
                MaxStreamNodes,
                ParticleSystemSimulationSpace.World,
                ParticleSystemRenderSpace.World,
                profile != null ? (profile.viscousJetSlugMesh != null ? profile.viscousJetSlugMesh : profile.viscousDropletMesh) : null,
                profile != null ? profile.particleLiquidMaterial : null,
                out _jetSlugsPsRenderer);

            // 3. GPZ_ViscousBlobs_PS (Cohesive flat-crowned merged liquid puddles & drip heads attached to exact live skinned triangles)
            var blobsGo = new GameObject("GPZ_ViscousBlobs_PS");
            blobsGo.transform.SetParent(_runtimeRoot.transform, false);
            _blobsPs = blobsGo.AddComponent<ParticleSystem>();
            ConfigureManualMeshParticleSystem(
                _blobsPs,
                MaxBlobs,
                ParticleSystemSimulationSpace.World,
                ParticleSystemRenderSpace.World,
                profile != null ? profile.viscousDropletMesh : null,
                profile != null ? profile.particleLiquidMaterial : null,
                out _blobsPsRenderer);

            // 4. GPZ_DripRivuletMesh (Dynamic surface-locked 5-vertex rounded 3D rivulets re-evaluated on GPU-deformed skin every frame!)
            var rivGo = new GameObject("GPZ_DripRivuletMesh");
            rivGo.transform.SetParent(_runtimeRoot.transform, false);
            rivGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            rivGo.transform.localScale = Vector3.one;
            _dripRivuletMesh = new Mesh { name = "GPZ_DripRivuletDynamicMesh", hideFlags = HideFlags.DontSave };
            _dripRivuletMesh.MarkDynamic();
            _dripRivuletFilter = rivGo.AddComponent<MeshFilter>();
            _dripRivuletFilter.sharedMesh = _dripRivuletMesh;
            _dripRivuletRenderer = rivGo.AddComponent<MeshRenderer>();
            _dripRivuletRenderer.sharedMaterial = profile != null ? profile.particleLiquidMaterial : null;
            _dripRivuletRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _dripRivuletRenderer.receiveShadows = false;
            _dripRivuletRenderer.enabled = false;
        }

        private static void ConfigureManualMeshParticleSystem(
            ParticleSystem ps,
            int maxParticles,
            ParticleSystemSimulationSpace simSpace,
            ParticleSystemRenderSpace alignment,
            Mesh mesh,
            Material material,
            out ParticleSystemRenderer psr)
        {
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 1000f;
            main.startLifetime = 100000f;
            main.startSpeed = 0f;
            main.startSize3D = true;
            main.startRotation3D = true;
            main.simulationSpace = simSpace;
            main.maxParticles = maxParticles;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;

            psr = ps.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.Mesh;
            psr.mesh = mesh;
            psr.alignment = alignment;
            psr.sharedMaterial = material;
            psr.enableGPUInstancing = true;
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;
            psr.enabled = false;

            ps.Play(false);
            ps.Pause(false);
        }

        private void DestroyRuntimeObjects()
        {
            if (_jetStreamMesh != null)
            {
                if (Application.isPlaying) Destroy(_jetStreamMesh);
                else DestroyImmediate(_jetStreamMesh);
                _jetStreamMesh = null;
            }
            if (_dripRivuletMesh != null)
            {
                if (Application.isPlaying) Destroy(_dripRivuletMesh);
                else DestroyImmediate(_dripRivuletMesh);
                _dripRivuletMesh = null;
            }
            if (_runtimeRoot != null)
            {
                if (Application.isPlaying) Destroy(_runtimeRoot);
                else DestroyImmediate(_runtimeRoot);
                _runtimeRoot = null;
            }
            _jetStreamFilter = null;
            _jetStreamRenderer = null;
            _jetSlugsPs = null;
            _jetSlugsPsRenderer = null;
            _blobsPs = null;
            _blobsPsRenderer = null;
            _dripRivuletFilter = null;
            _dripRivuletRenderer = null;
            _cachedKneelCtrl = null;

            _boundCharacterRoot = null;
            _boundPartnerRoot = null;
            _boundPlugSmr = null;
            _boundPartnerSmr = null;
            _bodyCollider.Clear();
            _faceCollider.Clear();
            _plugCollider.Clear();
            _partnerCollider.Clear();
        }

        private Transform ResolveActiveCharacterRoot(out GPZOpenXRContactBridge gpz, out SoftBodyBreastController sb)
        {
            gpz = null;
            sb = null;

            if (menuController != null && menuController.TargetAnimator != null && menuController.TargetAnimator.gameObject.activeInHierarchy)
            {
                Transform root = menuController.TargetAnimator.transform;
                gpz = root.GetComponent<GPZOpenXRContactBridge>() ?? root.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                sb = root.GetComponent<SoftBodyBreastController>() ?? root.GetComponentInChildren<SoftBodyBreastController>(true);
                return root;
            }

            foreach (var candidate in FindObjectsByType<GPZOpenXRContactBridge>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (candidate != null && candidate.gameObject.activeInHierarchy)
                {
                    gpz = candidate;
                    sb = candidate.softBody != null ? candidate.softBody : candidate.GetComponent<SoftBodyBreastController>();
                    return candidate.transform;
                }
            }

            return null;
        }

        private void ResolveReferencesIfNeeded()
        {
            if (voiceController == null)
                voiceController = GetComponent<PlayableVoiceAndCountdownController>() ?? FindFirstObjectByType<PlayableVoiceAndCountdownController>(FindObjectsInactive.Include);
            if (menuController == null)
                menuController = FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            if (appearanceController == null)
                appearanceController = FindFirstObjectByType<CharacterAppearanceController>(FindObjectsInactive.Include);
            if (_cachedMenuInputPlace == null && menuController != null)
                _cachedMenuInputPlace = menuController.GetComponent<SettingsMenuInputAndPlacement>() ?? FindFirstObjectByType<SettingsMenuInputAndPlacement>(FindObjectsInactive.Include);
            if (_cachedSceneFader == null)
                _cachedSceneFader = (menuController != null && menuController.SceneFader != null)
                    ? menuController.SceneFader
                    : FindFirstObjectByType<SceneTransitionFader>(FindObjectsInactive.Include);
        }
    }
}
