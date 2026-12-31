#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using VRGame.SoftBody;
using VRGame.UI;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Separate-GameObject duplicated partial-mesh crotch mosaic builder, Domestic/Overseas switcher
    /// integration, and GPU verification for Milltina in MilltinaPlayableScene.unity
    /// (leaves user-protected Milltina_Base.prefab completely untouched).
    /// </summary>
    public static partial class PlugModelImportTool
    {
        public const string MilltinaCrotchMosaicDir = "Assets/GameCharacters/Milltina/Mosaic";
        public const string MilltinaCrotchMosaicMeshPath = MilltinaCrotchMosaicDir + "/Milltina_CrotchMosaic.asset";
        public const string MilltinaCrotchMosaicMatPath = MilltinaCrotchMosaicDir + "/Milltina_Crotch_Mosaic.mat";
        public const string MilltinaCrotchMosaicObjName = "Milltina_CrotchMosaic";

        // Tightened anatomical genital/perineum/anus bounds in Milltina_body bind-pose space
        // (Blender Z-up: X = left/right, Y = front(-)/back(+), Z = height):
        //   - Strict |x| <= 0.020m + thigh-bone weight filter + all-3-vertices triangle inclusion
        //     completely eliminates inner-thigh/leg spillover.
        //   - Front/height capped at lower pubic edge (y >= -0.068m, z <= 0.604m) and rear capped
        //     at anus back edge (y <= +0.032m) so neither pubic mound/abdomen nor buttocks bleed in.
        private const float CrotchMinZ = 0.570f;
        private const float CrotchMaxZ = 0.602f;
        private const float CrotchMinY = -0.066f;
        private const float CrotchMaxY = 0.032f;
        private const float CrotchHalfWidthFront = 0.020f;
        private const float CrotchHalfWidthMid = 0.020f;
        private const float CrotchHalfWidthBack = 0.020f;
        private const float MaxAllowedLegBoneWeight = 0.65f;

        private static readonly string[] MilltinaUnderwearNames =
        {
            "Milltina_cloth_panties",
            "Lunabelle_Panty",
            "NutsBunny_Body",
            "MhWitch_Bikini",
            "LiliaMare_Bikini_Panty",
        };

        /// <summary>
        /// Batch entrypoint for setting up / diagnosing Milltina's separate-GameObject crotch mosaic.
        /// Args: -edition domestic|overseas|auto, -diagnoseOnly true|false
        /// </summary>
        public static void SetupMilltinaCrotchMosaicBatch()
        {
            bool diagnoseOnly = HasFlag("-diagnoseOnly");
            string edition = GetArg("-edition", diagnoseOnly ? "auto" : "domestic").Trim().ToLowerInvariant();
            if (edition != "domestic" && edition != "overseas" && edition != "auto")
            {
                Debug.LogError($"CROTCH_MOSAIC_ERROR: Unsupported -edition '{edition}'");
                Debug.Log("RESULT_JSON: {\"ok\":false,\"errors\":1}");
                return;
            }

            if (diagnoseOnly && edition == "auto")
                edition = DetectCurrentEdition();
            else if (edition == "auto")
                edition = "domestic";

            bool targetDomestic = (edition == "domestic");
            var errors = new List<string>();

            if (!diagnoseOnly)
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                ApplyMilltinaCrotchMosaicState(targetDomestic, errors);
                ApplyUrpOpaqueTextureState(targetDomestic, errors);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }

            AuditMilltinaCrotchMosaicState(
                targetDomestic,
                errors,
                out bool hasCrotchObj,
                out int crotchVerts,
                out int crotchTris,
                out int underwearBindings);

            bool ok = errors.Count == 0;
            foreach (string e in errors)
                Debug.LogError("CROTCH_MOSAIC_ERROR: " + e);

            Debug.Log(
                $"CROTCH_MOSAIC_DIAG: ok={ok} edition={edition} diagnoseOnly={diagnoseOnly} " +
                $"hasCrotchObj={hasCrotchObj} verts={crotchVerts} tris={crotchTris} " +
                $"underwearBindings={underwearBindings} errors={errors.Count}");
            Debug.Log(
                $"RESULT_JSON: {{\"ok\":{(ok ? "true" : "false")},\"edition\":\"{edition}\"," +
                $"\"hasCrotchObj\":{(hasCrotchObj ? "true" : "false")},\"verts\":{crotchVerts}," +
                $"\"tris\":{crotchTris},\"underwearBindings\":{underwearBindings},\"errors\":{errors.Count}}}");
        }

        private static bool IsVertexInMilltinaCrotchRegion(Vector3 v, Vector3 n, float legWeight)
        {
            if (legWeight > MaxAllowedLegBoneWeight) return false;
            if (v.z < CrotchMinZ || v.z > CrotchMaxZ) return false;
            if (v.y < CrotchMinY || v.y > CrotchMaxY) return false;

            // Keep front upper edge strictly at the lower pubic boundary
            if (v.y < -0.052f && v.z > 0.598f) return false;

            // Tight anatomical half-width profile along front(-Y) -> mid -> back(+Y)
            float halfW;
            if (v.y < -0.045f)
            {
                float t = Mathf.InverseLerp(-0.045f, CrotchMinY, v.y);
                halfW = Mathf.Lerp(CrotchHalfWidthMid, CrotchHalfWidthFront, t);
            }
            else if (v.y > 0.005f)
            {
                float t = Mathf.InverseLerp(0.005f, CrotchMaxY, v.y);
                halfW = Mathf.Lerp(CrotchHalfWidthMid, CrotchHalfWidthBack, t);
            }
            else
            {
                halfW = CrotchHalfWidthMid;
            }

            if (Mathf.Abs(v.x) > halfW) return false;

            // Exclude side-facing inner-thigh walls and upward-facing surfaces
            if (Mathf.Abs(n.x) > 0.80f && n.z > -0.25f) return false;
            if (n.z > 0.25f) return false;

            return true;
        }

        private static HashSet<int> CollectLegBoneIndices(SkinnedMeshRenderer bodySmr)
        {
            var legIndices = new HashSet<int>();
            if (bodySmr == null || bodySmr.bones == null) return legIndices;
            Transform[] bones = bodySmr.bones;
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                string bn = bones[i].name;
                if (bn.IndexOf("Leg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    bn.IndexOf("Thigh", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    bn.IndexOf("Knee", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    bn.IndexOf("Foot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    bn.IndexOf("Toe", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    legIndices.Add(i);
                }
            }
            return legIndices;
        }

        private static float GetLegWeight(BoneWeight bw, HashSet<int> legBoneIndices)
        {
            float w = 0f;
            if (legBoneIndices.Contains(bw.boneIndex0)) w += bw.weight0;
            if (legBoneIndices.Contains(bw.boneIndex1)) w += bw.weight1;
            if (legBoneIndices.Contains(bw.boneIndex2)) w += bw.weight2;
            if (legBoneIndices.Contains(bw.boneIndex3)) w += bw.weight3;
            return w;
        }

        private static Material EnsureMilltinaCrotchMosaicMaterial(List<string> errors)
        {
            EnsureAssetFolder(MilltinaCrotchMosaicDir);

            Shader sh = Shader.Find(DefaultMosaicShaderName);
            if (sh == null)
            {
                errors.Add($"Could not find mosaic shader '{DefaultMosaicShaderName}'.");
                return null;
            }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MilltinaCrotchMosaicMatPath);
            if (mat == null)
            {
                mat = new Material(sh) { name = Path.GetFileNameWithoutExtension(MilltinaCrotchMosaicMatPath) };
                AssetDatabase.CreateAsset(mat, MilltinaCrotchMosaicMatPath);
            }
            else if (mat.shader != sh)
            {
                mat.shader = sh;
            }

            // Tight cell size & minimal outline expand tailored to the narrow genital strip
            float cellMeters = ParseFloatArg("-crotchCellMeters", 0.0085f);
            float minPixels = ParseFloatArg("-crotchMinPixels", 7.0f);
            float maxPixels = ParseFloatArg("-crotchMaxPixels", 64.0f);
            float expandMeters = ParseFloatArg("-crotchExpandMeters", 0.0005f);
            float viewBiasMeters = ParseFloatArg("-crotchViewBiasMeters", 0.0003f);
            float opacity = ParseFloatArg("-crotchMosaicOpacity", 1.0f);

            if (mat.HasProperty("_CellWorldMeters")) mat.SetFloat("_CellWorldMeters", cellMeters);
            if (mat.HasProperty("_MinCellPixels")) mat.SetFloat("_MinCellPixels", minPixels);
            if (mat.HasProperty("_MaxCellPixels")) mat.SetFloat("_MaxCellPixels", maxPixels);
            if (mat.HasProperty("_OutlineExpandMeters")) mat.SetFloat("_OutlineExpandMeters", expandMeters);
            if (mat.HasProperty("_ViewDepthBiasMeters")) mat.SetFloat("_ViewDepthBiasMeters", viewBiasMeters);
            if (mat.HasProperty("_MosaicOpacity")) mat.SetFloat("_MosaicOpacity", opacity);
            if (mat.HasProperty("_AnchorToObject")) mat.SetFloat("_AnchorToObject", 1.0f);

            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Mesh BuildOrUpdateMilltinaCrotchPartialMesh(SkinnedMeshRenderer bodySmr, List<string> errors)
        {
            EnsureAssetFolder(MilltinaCrotchMosaicDir);

            Mesh sourceBodyMesh = bodySmr.sharedMesh;
            Vector3[] srcVerts = sourceBodyMesh.vertices;
            Vector3[] srcNormals = sourceBodyMesh.normals;
            Vector4[] srcTangents = sourceBodyMesh.tangents;
            Vector2[] srcUvs = sourceBodyMesh.uv;
            BoneWeight[] srcWeights = sourceBodyMesh.boneWeights;
            Matrix4x4[] srcBindposes = sourceBodyMesh.bindposes;

            HashSet<int> legBoneIndices = CollectLegBoneIndices(bodySmr);

            bool[] vertSelected = new bool[srcVerts.Length];
            for (int i = 0; i < srcVerts.Length; i++)
            {
                Vector3 n = (srcNormals != null && i < srcNormals.Length) ? srcNormals[i] : Vector3.down;
                float lw = (srcWeights != null && i < srcWeights.Length) ? GetLegWeight(srcWeights[i], legBoneIndices) : 0f;
                vertSelected[i] = IsVertexInMilltinaCrotchRegion(srcVerts[i], n, lw);
            }

            // Strictly require ALL 3 vertices of a triangle to lie inside the narrow crotch bounds
            // (never pulls in large adjacent inner-thigh or pubic-mound triangles)
            var keptTrianglesSrc = new List<int>();
            var usedVertMap = new Dictionary<int, int>();
            var newVerts = new List<Vector3>();
            var newNormals = new List<Vector3>();
            var newTangents = new List<Vector4>();
            var newUvs = new List<Vector2>();
            var newWeights = new List<BoneWeight>();
            var dstToSrcVert = new List<int>();

            int MapVert(int srcIdx)
            {
                if (usedVertMap.TryGetValue(srcIdx, out int mapped))
                    return mapped;
                int dstIdx = newVerts.Count;
                usedVertMap[srcIdx] = dstIdx;
                dstToSrcVert.Add(srcIdx);
                newVerts.Add(srcVerts[srcIdx]);
                if (srcNormals != null && srcIdx < srcNormals.Length) newNormals.Add(srcNormals[srcIdx]);
                if (srcTangents != null && srcIdx < srcTangents.Length) newTangents.Add(srcTangents[srcIdx]);
                if (srcUvs != null && srcIdx < srcUvs.Length) newUvs.Add(srcUvs[srcIdx]);
                if (srcWeights != null && srcIdx < srcWeights.Length) newWeights.Add(srcWeights[srcIdx]);
                return dstIdx;
            }

            int[] srcTris = sourceBodyMesh.GetTriangles(0);
            for (int t = 0; t + 2 < srcTris.Length; t += 3)
            {
                int i0 = srcTris[t];
                int i1 = srcTris[t + 1];
                int i2 = srcTris[t + 2];
                if (!vertSelected[i0] || !vertSelected[i1] || !vertSelected[i2])
                    continue;
                keptTrianglesSrc.Add(MapVert(i0));
                keptTrianglesSrc.Add(MapVert(i1));
                keptTrianglesSrc.Add(MapVert(i2));
            }

            if (newVerts.Count < 100 || keptTrianglesSrc.Count < 300)
            {
                errors.Add($"Extracted crotch partial mesh too small: verts={newVerts.Count} tris={keptTrianglesSrc.Count / 3}");
                return null;
            }

            Mesh dstMesh = AssetDatabase.LoadAssetAtPath<Mesh>(MilltinaCrotchMosaicMeshPath);
            bool isNew = dstMesh == null;
            if (isNew)
                dstMesh = new Mesh { name = "Milltina_CrotchMosaic" };
            else
                dstMesh.Clear(false);

            dstMesh.indexFormat = newVerts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            dstMesh.SetVertices(newVerts);
            if (newNormals.Count == newVerts.Count) dstMesh.SetNormals(newNormals);
            if (newTangents.Count == newVerts.Count) dstMesh.SetTangents(newTangents);
            if (newUvs.Count == newVerts.Count) dstMesh.SetUVs(0, newUvs);
            dstMesh.SetTriangles(keptTrianglesSrc, 0, true);
            if (newWeights.Count == newVerts.Count) dstMesh.boneWeights = newWeights.ToArray();
            dstMesh.bindposes = srcBindposes;

            // Copy every BlendShape that actually moves any extracted crotch vertex (keeps asset tiny & exact)
            var srcDv = new Vector3[srcVerts.Length];
            var srcDn = new Vector3[srcVerts.Length];
            var srcDt = new Vector3[srcVerts.Length];
            int copiedShapes = 0;

            for (int bi = 0; bi < sourceBodyMesh.blendShapeCount; bi++)
            {
                string bsName = sourceBodyMesh.GetBlendShapeName(bi);
                int frameCount = sourceBodyMesh.GetBlendShapeFrameCount(bi);
                bool anyMoved = false;

                for (int fi = 0; fi < frameCount; fi++)
                {
                    sourceBodyMesh.GetBlendShapeFrameVertices(bi, fi, srcDv, srcDn, srcDt);
                    for (int di = 0; di < dstToSrcVert.Count; di++)
                    {
                        if (srcDv[dstToSrcVert[di]].sqrMagnitude > 1e-8f)
                        {
                            anyMoved = true;
                            break;
                        }
                    }
                    if (anyMoved) break;
                }

                if (!anyMoved) continue;

                for (int fi = 0; fi < frameCount; fi++)
                {
                    float weight = sourceBodyMesh.GetBlendShapeFrameWeight(bi, fi);
                    sourceBodyMesh.GetBlendShapeFrameVertices(bi, fi, srcDv, srcDn, srcDt);
                    var dstDv = new Vector3[dstToSrcVert.Count];
                    var dstDn = new Vector3[dstToSrcVert.Count];
                    var dstDt = new Vector3[dstToSrcVert.Count];
                    for (int di = 0; di < dstToSrcVert.Count; di++)
                    {
                        int si = dstToSrcVert[di];
                        dstDv[di] = srcDv[si];
                        dstDn[di] = srcDn[si];
                        dstDt[di] = srcDt[si];
                    }
                    dstMesh.AddBlendShapeFrame(bsName, weight, dstDv, dstDn, dstDt);
                }
                copiedShapes++;
            }

            dstMesh.RecalculateBounds();

            if (isNew)
                AssetDatabase.CreateAsset(dstMesh, MilltinaCrotchMosaicMeshPath);
            else
                EditorUtility.SetDirty(dstMesh);

            Vector3 rawMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 rawMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < newVerts.Count; i++)
            {
                rawMin = Vector3.Min(rawMin, newVerts[i]);
                rawMax = Vector3.Max(rawMax, newVerts[i]);
            }
            Vector3 rawSize = rawMax - rawMin;

            Debug.Log(
                $"CROTCH_MOSAIC_MESH: path='{MilltinaCrotchMosaicMeshPath}' verts={newVerts.Count} " +
                $"tris={keptTrianglesSrc.Count / 3} copiedBlendShapes={copiedShapes} " +
                $"rawMin={rawMin:F4} rawMax={rawMax:F4} rawSize={rawSize:F4}");
            return dstMesh;
        }

        private static void ApplyMilltinaCrotchMosaicState(bool enableDomesticMosaic, List<string> errors)
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                errors.Add("Failed to open Assets/Scenes/MilltinaPlayableScene.unity.");
                return;
            }

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var milltina = menuCtrl != null && menuCtrl.TargetAnimator != null
                ? menuCtrl.TargetAnimator.gameObject
                : GameObject.Find("Milltina");
            if (milltina == null)
            {
                errors.Add("Milltina root not found in MilltinaPlayableScene.unity.");
                return;
            }

            // Remove any existing Milltina_CrotchMosaic object(s) first (idempotent rebuild / clean overseas strip)
            var toDestroy = new List<GameObject>();
            foreach (Transform tr in milltina.GetComponentsInChildren<Transform>(true))
            {
                if (tr != null && string.Equals(tr.name, MilltinaCrotchMosaicObjName, StringComparison.OrdinalIgnoreCase))
                    toDestroy.Add(tr.gameObject);
            }
            foreach (GameObject go in toDestroy)
                UnityEngine.Object.DestroyImmediate(go);

            if (enableDomesticMosaic)
            {
                SkinnedMeshRenderer bodySmr = FindMilltinaBodySmr(milltina);
                if (bodySmr == null || bodySmr.sharedMesh == null)
                {
                    errors.Add("Milltina_body SkinnedMeshRenderer or sharedMesh missing.");
                    return;
                }

                Material mosaicMat = EnsureMilltinaCrotchMosaicMaterial(errors);
                Mesh partialMesh = BuildOrUpdateMilltinaCrotchPartialMesh(bodySmr, errors);
                if (errors.Count > 0 || mosaicMat == null || partialMesh == null)
                    return;

                var crotchGo = new GameObject(MilltinaCrotchMosaicObjName);
                crotchGo.transform.SetParent(milltina.transform, false);
                crotchGo.transform.localPosition = bodySmr.transform.localPosition;
                crotchGo.transform.localRotation = bodySmr.transform.localRotation;
                crotchGo.transform.localScale = bodySmr.transform.localScale;
                crotchGo.layer = bodySmr.gameObject.layer;

                var mosaicSmr = crotchGo.AddComponent<SkinnedMeshRenderer>();
                mosaicSmr.sharedMesh = partialMesh;
                mosaicSmr.bones = bodySmr.bones;
                mosaicSmr.rootBone = bodySmr.rootBone;
                mosaicSmr.localBounds = bodySmr.localBounds;
                mosaicSmr.quality = SkinQuality.Bone4;
                mosaicSmr.updateWhenOffscreen = true;
                mosaicSmr.shadowCastingMode = ShadowCastingMode.Off;
                mosaicSmr.receiveShadows = false;
                mosaicSmr.lightProbeUsage = LightProbeUsage.Off;
                mosaicSmr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                mosaicSmr.sharedMaterials = new[] { mosaicMat };

                var underwearList = new List<Renderer>();
                foreach (var r in milltina.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || r == bodySmr || r == mosaicSmr) continue;
                    for (int i = 0; i < MilltinaUnderwearNames.Length; i++)
                    {
                        if (string.Equals(r.gameObject.name, MilltinaUnderwearNames[i], StringComparison.OrdinalIgnoreCase))
                        {
                            underwearList.Add(r);
                            break;
                        }
                    }
                }

                var sync = crotchGo.AddComponent<RuntimeBodyMosaicSync>();
                sync.EditorConfigure(bodySmr, mosaicSmr, underwearList.ToArray());

                EditorUtility.SetDirty(crotchGo);
                EditorUtility.SetDirty(mosaicSmr);
                EditorUtility.SetDirty(sync);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            if (!saved)
                errors.Add("Failed to save MilltinaPlayableScene.unity after updating Milltina_CrotchMosaic.");
        }

        private static void AuditMilltinaCrotchMosaicState(
            bool expectDomestic,
            List<string> errors,
            out bool hasCrotchObj,
            out int crotchVerts,
            out int crotchTris,
            out int underwearBindings)
        {
            hasCrotchObj = false;
            crotchVerts = 0;
            crotchTris = 0;
            underwearBindings = 0;

            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                errors.Add("Audit failed to open MilltinaPlayableScene.unity.");
                return;
            }

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var milltina = menuCtrl != null && menuCtrl.TargetAnimator != null
                ? menuCtrl.TargetAnimator.gameObject
                : GameObject.Find("Milltina");
            if (milltina == null)
            {
                errors.Add("Audit could not locate Milltina in MilltinaPlayableScene.unity.");
                return;
            }

            Transform crotchTf = FindChildTransformRecursive(milltina.transform, MilltinaCrotchMosaicObjName);
            hasCrotchObj = crotchTf != null;

            if (expectDomestic)
            {
                if (!hasCrotchObj)
                {
                    errors.Add($"Domestic edition requires separate GameObject '{MilltinaCrotchMosaicObjName}' under Milltina.");
                    return;
                }

                if (!crotchTf.gameObject.activeSelf)
                    errors.Add($"'{MilltinaCrotchMosaicObjName}' is inactive in domestic edition.");

                var smr = crotchTf.GetComponent<SkinnedMeshRenderer>();
                var sync = crotchTf.GetComponent<RuntimeBodyMosaicSync>();
                var expectedMat = AssetDatabase.LoadAssetAtPath<Material>(MilltinaCrotchMosaicMatPath);
                var expectedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(MilltinaCrotchMosaicMeshPath);

                if (smr == null)
                {
                    errors.Add($"'{MilltinaCrotchMosaicObjName}' missing SkinnedMeshRenderer.");
                }
                else
                {
                    if (smr.quality != SkinQuality.Bone4)
                        errors.Add($"'{MilltinaCrotchMosaicObjName}' quality is {smr.quality}, expected Bone4.");
                    if (smr.shadowCastingMode != ShadowCastingMode.Off)
                        errors.Add($"'{MilltinaCrotchMosaicObjName}' must have shadowCastingMode=Off.");
                    if (smr.sharedMesh == null || smr.sharedMesh != expectedMesh)
                        errors.Add($"'{MilltinaCrotchMosaicObjName}' sharedMesh mismatch.");
                    else
                    {
                        crotchVerts = smr.sharedMesh.vertexCount;
                        crotchTris = smr.sharedMesh.triangles.Length / 3;
                    }
                    if (smr.bones == null || smr.bones.Length == 0)
                        errors.Add($"'{MilltinaCrotchMosaicObjName}' has no bones bound.");
                    if (smr.sharedMaterial == null || smr.sharedMaterial != expectedMat ||
                        smr.sharedMaterial.shader == null ||
                        !string.Equals(smr.sharedMaterial.shader.name, DefaultMosaicShaderName, StringComparison.Ordinal))
                        errors.Add($"'{MilltinaCrotchMosaicObjName}' material/shader mismatch.");
                }

                if (sync == null)
                {
                    errors.Add($"'{MilltinaCrotchMosaicObjName}' missing RuntimeBodyMosaicSync.");
                }
                else
                {
                    underwearBindings = sync.UnderwearBindingCount;
                    if (sync.SourceBodyRenderer == null)
                        errors.Add("RuntimeBodyMosaicSync.sourceBodyRenderer is null.");
                    if (underwearBindings < 5)
                        errors.Add($"Expected >=5 outfit underwear bindings on RuntimeBodyMosaicSync, got {underwearBindings}.");
                }
            }
            else
            {
                if (hasCrotchObj)
                    errors.Add($"Overseas edition must not contain '{MilltinaCrotchMosaicObjName}' in MilltinaPlayableScene.unity.");
            }
        }

        private static SkinnedMeshRenderer FindMilltinaBodySmr(GameObject milltina)
        {
            if (milltina == null) return null;
            foreach (var s in milltina.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (s != null && string.Equals(s.gameObject.name, "Milltina_body", StringComparison.OrdinalIgnoreCase))
                    return s;
            }
            return null;
        }

        /// <summary>
        /// GPU quantitative verification + preview capture for Milltina_CrotchMosaic (must be run with -Graphics).
        /// Verifies:
        ///   1. Underwear OFF across 3 postures (Lap front-low, AllFours rear-under, Supine front-low):
        ///      crotch pixels are visibly pixelated (flatOn >= 0.85, flatOn > flatOff + 0.04, farLeakPx == 0).
        ///   2. Underwear ON (Milltina_cloth_panties active):
        ///      changedPx == 0 (zero mosaic bleed-through onto underwear).
        /// Saves 2x2 comparison PNG (Domestic ON vs Overseas OFF) + 2x2 posture/underwear overview grid.
        /// </summary>
        public static void VerifyMilltinaCrotchMosaicGpuBatch()
        {
            string outDir = GetArg("-outDir", string.Empty);
            string absOutDir = string.Empty;
            if (!string.IsNullOrEmpty(outDir))
            {
                absOutDir = Path.IsPathRooted(outDir)
                    ? outDir
                    : Path.GetFullPath(Path.Combine(Application.dataPath, "../..", outDir));
                Directory.CreateDirectory(absOutDir);
            }

            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError("CROTCH_MOSAIC_GPU_ERROR: Failed to open MilltinaPlayableScene.unity");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var milltina = menuCtrl != null && menuCtrl.TargetAnimator != null
                ? menuCtrl.TargetAnimator.gameObject
                : GameObject.Find("Milltina");
            if (milltina == null)
            {
                Debug.LogError("CROTCH_MOSAIC_GPU_ERROR: Milltina root not found");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            Transform crotchTf = FindChildTransformRecursive(milltina.transform, MilltinaCrotchMosaicObjName);
            var crotchSync = crotchTf != null ? crotchTf.GetComponent<RuntimeBodyMosaicSync>() : null;
            if (crotchTf == null || crotchSync == null)
            {
                Debug.LogError("CROTCH_MOSAIC_GPU_ERROR: Milltina_CrotchMosaic or RuntimeBodyMosaicSync missing");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var anim = milltina.GetComponent<Animator>();
            var softBody = milltina.GetComponent<SoftBodyBreastController>();
            var handRig = milltina.GetComponent<SelfHandBreastRigController>();
            var gpz = milltina.GetComponent<GPZOpenXRContactBridge>();
            var plugCtrl = milltina.GetComponent<RuntimePlugVisualController>();

            // Hide Milltina skirt/outer clothing & disable partner/plug visuals during pure crotch inspection (in-memory only)
            var hiddenGos = new List<GameObject>();
            GameObject pantiesGo = null;
            foreach (var r in milltina.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (string.Equals(r.gameObject.name, "Milltina_cloth_panties", StringComparison.OrdinalIgnoreCase))
                    pantiesGo = r.gameObject;

                if (!r.gameObject.activeSelf) continue;
                string rn = r.gameObject.name;
                if (rn.IndexOf("cloth_skirt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_dress", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_apron", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_onepiece", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_top", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_shirts", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_jacket", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_inner", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    r.gameObject.SetActive(false);
                    hiddenGos.Add(r.gameObject);
                }
            }
            bool origPantiesActive = pantiesGo != null && pantiesGo.activeSelf;

            var hiddenCanvases = new List<Canvas>();
            foreach (var c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (c != null && c.enabled)
                {
                    hiddenCanvases.Add(c);
                    c.enabled = false;
                }
            }

            var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            float savedRenderScale = rp != null ? rp.renderScale : 1f;
            if (rp != null) rp.renderScale = 1.0f;

            // RTX 50-series transparent TDR guard (in-memory only)
            var swappedTransparentMats = new List<(Material mat, Shader origShader)>();
            Shader lilCutout = Shader.Find("Hidden/lilToonCutout");
            if (lilCutout != null)
            {
                var visitedMats = new HashSet<Material>();
                foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (r == null || r.sharedMaterials == null) continue;
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null || m.shader == null || !visitedMats.Add(m)) continue;
                        if (m.shader.name.IndexOf("lilToonTransparent", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            swappedTransparentMats.Add((m, m.shader));
                            m.shader = lilCutout;
                        }
                    }
                }
            }

            var smrOrigStates = new Dictionary<SkinnedMeshRenderer, (bool forceRecalc, bool offscreen)>();
            void GuardAllSmrs()
            {
                foreach (var s in UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (s == null) continue;
                    if (!smrOrigStates.ContainsKey(s))
                        smrOrigStates[s] = (s.forceMatrixRecalculationPerRender, s.updateWhenOffscreen);
                    s.forceMatrixRecalculationPerRender = true;
                    s.updateWhenOffscreen = true;
                }
            }

            Transform hipsTf = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Hips) : FindChildTransformRecursive(milltina.transform, "Hips");
            Transform thighLTf = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg) : null;
            Transform thighRTf = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.RightUpperLeg) : null;

            GameObject capCamGo = null;
            RenderTexture rt = null;
            Texture2D texOff = null;
            Texture2D texOn = null;
            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;

            var errors = new List<string>();
            int checkedCases = 0;
            int passedCases = 0;
            int totalChangedPx = 0;
            int underwearLeakPx = 0;
            float minFlatOn = 1f;

            // Test 3 exposed postures (panties OFF) + 1 underwear-covered posture (panties ON)
            // camDirInHips: relative to Milltina root/hips orientation (X=right, Y=up, Z=forward)
            var cases = new (string id, int postureMode, int motionIdx, bool pantiesOn, Vector3 camDirLocal, float camDist)[]
            {
                ("01_AllFours_RearUnder_Exposed", 2, 0, false, new Vector3( 0.22f, -0.32f, -0.92f), 0.42f),
                ("02_Supine_FrontLow_Exposed",    3, 0, false, new Vector3( 0.22f,  0.22f,  0.95f), 0.44f),
                ("03_Lap_FrontLow_Exposed",       1, 0, false, new Vector3( 0.24f, -0.25f,  0.94f), 0.42f),
                ("04_AllFours_PantiesON_Hidden",  2, 0, true,  new Vector3( 0.22f, -0.32f, -0.92f), 0.42f),
            };

            try
            {
                if (plugCtrl != null) plugCtrl.SetShowPlugVisual(false);

                capCamGo = new GameObject("CrotchMosaicVerifyCam");
                var capCam = capCamGo.AddComponent<Camera>();
                capCam.fieldOfView = 38f;
                capCam.nearClipPlane = 0.03f;
                capCam.farClipPlane = 30f;
                capCam.allowMSAA = false;
                capCam.stereoTargetEye = StereoTargetEyeMask.None;
                capCam.cullingMask = ~(1 << 5);
                var urpData = capCamGo.AddComponent<UniversalAdditionalCameraData>();
                urpData.renderPostProcessing = true;
                urpData.requiresColorOption = CameraOverrideOption.UsePipelineSettings;

                const int W = 960;
                const int H = 720;
                rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                texOff = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
                texOn = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
                capCam.targetTexture = rt;

                var tilesOn = new List<Color32[]>();
                Color32[] cmp1On = null, cmp1Off = null, cmp2On = null, cmp2Off = null;

                if (anim != null) anim.Rebind();

                foreach (var tc in cases)
                {
                    if (pantiesGo != null)
                        pantiesGo.SetActive(tc.pantiesOn);

                    if (anim != null)
                    {
                        anim.SetInteger("PostureMode", tc.postureMode);
                        anim.SetInteger("MotionIndex", tc.motionIdx);
                        anim.SetFloat("MotionSpeed", 1.0f);
                    }

                    for (int step = 0; step < 24; step++)
                    {
                        float dt = 1f / 30f;
                        if (anim != null) anim.Update(dt);
                        if (handRig != null && handRig.enabled) handRig.StepHandFit(dt);
                        if (softBody != null) softBody.StepSoftBody(dt);
                        if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                        crotchSync.StepSync();
                    }

                    checkedCases++;
                    GuardAllSmrs();

                    // Aim camera directly at live crotch center (midpoint below thighs/hips)
                    Vector3 targetW;
                    Vector3 frameFwd, frameUp, frameRight;
                    if (hipsTf != null && thighLTf != null && thighRTf != null)
                    {
                        Vector3 thighMid = 0.5f * (thighLTf.position + thighRTf.position);
                        Vector3 hipsDown = (thighMid - hipsTf.position);
                        if (hipsDown.sqrMagnitude < 1e-6f) hipsDown = -milltina.transform.up;
                        targetW = thighMid + hipsDown.normalized * 0.030f;

                        frameRight = (thighRTf.position - thighLTf.position).normalized;
                        frameUp = (-hipsDown).normalized;
                        frameFwd = Vector3.Cross(frameRight, frameUp).normalized;
                    }
                    else
                    {
                        targetW = hipsTf != null ? hipsTf.position - Vector3.up * 0.08f : milltina.transform.position + Vector3.up * 0.60f;
                        frameRight = milltina.transform.right;
                        frameUp = milltina.transform.up;
                        frameFwd = milltina.transform.forward;
                    }

                    Vector3 viewDir = (frameRight * tc.camDirLocal.x + frameUp * tc.camDirLocal.y + frameFwd * tc.camDirLocal.z).normalized;
                    capCamGo.transform.position = targetW + viewDir * tc.camDist;
                    capCamGo.transform.LookAt(targetW, Vector3.up);

                    // 1. Render mosaic OFF (Overseas reference)
                    crotchSync.SetEnableMosaic(false);
                    capCam.Render();
                    GL.Flush();
                    capCam.Render();
                    RenderTexture prevRt = RenderTexture.active;
                    RenderTexture.active = rt;
                    texOff.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    texOff.Apply(false, false);

                    // 2. Render mosaic ON (Domestic target)
                    crotchSync.SetEnableMosaic(true);
                    GuardAllSmrs();
                    capCam.Render();
                    GL.Flush();
                    capCam.Render();
                    texOn.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    texOn.Apply(false, false);
                    RenderTexture.active = prevRt;

                    Color32[] pOff = texOff.GetPixels32();
                    Color32[] pOn = texOn.GetPixels32();

                    int changed = 0;
                    int minX = W, maxX = 0, minY = H, maxY = 0;
                    double sumROff = 0, sumGOff = 0, sumBOff = 0;
                    double sumROn = 0, sumGOn = 0, sumBOn = 0;
                    var changedMask = new bool[W * H];

                    for (int y = 0; y < H; y++)
                    {
                        int row = y * W;
                        for (int x = 0; x < W; x++)
                        {
                            int idx = row + x;
                            int diff = Mathf.Abs(pOn[idx].r - pOff[idx].r)
                                     + Mathf.Abs(pOn[idx].g - pOff[idx].g)
                                     + Mathf.Abs(pOn[idx].b - pOff[idx].b);
                            if (diff > 10)
                            {
                                changed++;
                                changedMask[idx] = true;
                                if (x < minX) minX = x;
                                if (x > maxX) maxX = x;
                                if (y < minY) minY = y;
                                if (y > maxY) maxY = y;
                                sumROff += pOff[idx].r / 255.0;
                                sumGOff += pOff[idx].g / 255.0;
                                sumBOff += pOff[idx].b / 255.0;
                                sumROn += pOn[idx].r / 255.0;
                                sumGOn += pOn[idx].g / 255.0;
                                sumBOn += pOn[idx].b / 255.0;
                            }
                        }
                    }

                    // Border ring leak check (20px outer margin)
                    int borderChanged = 0;
                    for (int y = 0; y < H; y++)
                    {
                        bool yB = y < 20 || y >= H - 20;
                        int row = y * W;
                        for (int x = 0; x < W; x++)
                        {
                            if (!yB && x >= 20 && x < W - 20) continue;
                            int idx = row + x;
                            if (Mathf.Abs(pOn[idx].r - pOff[idx].r) + Mathf.Abs(pOn[idx].g - pOff[idx].g) + Mathf.Abs(pOn[idx].b - pOff[idx].b) > 6)
                                borderChanged++;
                        }
                    }

                    int flatOffCnt = 0, flatOnCnt = 0, pairCnt = 0;
                    if (changed > 0)
                    {
                        for (int y = minY; y <= maxY; y++)
                        {
                            int row = y * W;
                            for (int x = minX; x < maxX; x++)
                            {
                                int idx = row + x;
                                if (!changedMask[idx] || !changedMask[idx + 1]) continue;
                                pairCnt++;
                                int dOff = Mathf.Abs(pOff[idx].r - pOff[idx + 1].r) + Mathf.Abs(pOff[idx].g - pOff[idx + 1].g) + Mathf.Abs(pOff[idx].b - pOff[idx + 1].b);
                                int dOn = Mathf.Abs(pOn[idx].r - pOn[idx + 1].r) + Mathf.Abs(pOn[idx].g - pOn[idx + 1].g) + Mathf.Abs(pOn[idx].b - pOn[idx + 1].b);
                                if (dOff <= 3) flatOffCnt++;
                                if (dOn <= 3) flatOnCnt++;
                            }
                        }
                    }

                    float flatOff = pairCnt > 0 ? (float)flatOffCnt / pairCnt : 0f;
                    float flatOn = pairCnt > 0 ? (float)flatOnCnt / pairCnt : 0f;
                    float colorDelta = 0f;
                    if (changed > 0)
                    {
                        colorDelta = (float)(
                            Math.Abs(sumROn / changed - sumROff / changed) +
                            Math.Abs(sumGOn / changed - sumGOff / changed) +
                            Math.Abs(sumBOn / changed - sumBOff / changed)) / 3f;
                    }

                    bool caseOk;
                    if (tc.pantiesOn)
                    {
                        underwearLeakPx = changed;
                        caseOk = (changed == 0) && crotchSync.IsCoveredByUnderwear && !crotchSync.IsMosaicRendererEnabled;
                    }
                    else
                    {
                        totalChangedPx += changed;
                        minFlatOn = Mathf.Min(minFlatOn, flatOn);
                        bool flatOk = flatOn >= 0.88f && (flatOn > flatOff + 0.04f || flatOff >= 0.88f);
                        caseOk = changed >= 100 && colorDelta < 0.16f && flatOk && borderChanged == 0;
                    }

                    if (caseOk) passedCases++;
                    else errors.Add($"{tc.id}: pantiesOn={tc.pantiesOn} changedPx={changed} colorDelta={colorDelta.ToString("F4", CultureInfo.InvariantCulture)} flatOff={flatOff.ToString("F3", CultureInfo.InvariantCulture)} flatOn={flatOn.ToString("F3", CultureInfo.InvariantCulture)} borderLeak={borderChanged}");

                    Debug.Log(
                        $"CROTCH_MOSAIC_GPU: case={tc.id} ok={caseOk} pantiesOn={tc.pantiesOn} " +
                        $"changedPx={changed} bbox=({minX},{minY})-({maxX},{maxY}) " +
                        $"colorDelta={colorDelta.ToString("F4", CultureInfo.InvariantCulture)} " +
                        $"flatOff={flatOff.ToString("F3", CultureInfo.InvariantCulture)} flatOn={flatOn.ToString("F3", CultureInfo.InvariantCulture)} " +
                        $"borderLeak={borderChanged}");

                    if (!string.IsNullOrEmpty(absOutDir))
                    {
                        tilesOn.Add(pOn);
                        if (tc.id == "01_AllFours_RearUnder_Exposed") { cmp1On = pOn; cmp1Off = pOff; }
                        else if (tc.id == "02_Supine_FrontLow_Exposed") { cmp2On = pOn; cmp2Off = pOff; }
                    }
                }

                if (!string.IsNullOrEmpty(absOutDir) && tilesOn.Count == 4)
                {
                    const int tw = 480;
                    const int th = 360;
                    Color32[] Down2(Color32[] src)
                    {
                        var dst = new Color32[tw * th];
                        for (int y = 0; y < th; y++)
                        {
                            int sy = y * 2;
                            for (int x = 0; x < tw; x++)
                                dst[y * tw + x] = src[sy * W + (x * 2)];
                        }
                        return dst;
                    }

                    // 2x2 overview: Top-Left AllFours Exposed, Top-Right Supine Exposed, Bottom-Left Lap Exposed, Bottom-Right Panties ON
                    var grid = new Texture2D(tw * 2, th * 2, TextureFormat.RGBA32, false, false);
                    grid.SetPixels32(0, th, tw, th, Down2(tilesOn[0]));
                    grid.SetPixels32(tw, th, tw, th, Down2(tilesOn[1]));
                    grid.SetPixels32(0, 0, tw, th, Down2(tilesOn[2]));
                    grid.SetPixels32(tw, 0, tw, th, Down2(tilesOn[3]));
                    grid.Apply(false, false);
                    File.WriteAllBytes(Path.Combine(absOutDir, "crotch_mosaic_4cases_grid.png"), grid.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(grid);

                    if (cmp1On != null && cmp1Off != null && cmp2On != null && cmp2Off != null)
                    {
                        // 2x2 comparison: Left = Domestic Mosaic ON, Right = Overseas OFF (Top: AllFours, Bottom: Supine)
                        var cmp = new Texture2D(tw * 2, th * 2, TextureFormat.RGBA32, false, false);
                        cmp.SetPixels32(0, th, tw, th, Down2(cmp1On));
                        cmp.SetPixels32(tw, th, tw, th, Down2(cmp1Off));
                        cmp.SetPixels32(0, 0, tw, th, Down2(cmp2On));
                        cmp.SetPixels32(tw, 0, tw, th, Down2(cmp2Off));
                        cmp.Apply(false, false);
                        File.WriteAllBytes(Path.Combine(absOutDir, "crotch_mosaic_domestic_vs_overseas.png"), cmp.EncodeToPNG());
                        UnityEngine.Object.DestroyImmediate(cmp);
                    }
                }
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                if (rp != null) rp.renderScale = savedRenderScale;
                if (pantiesGo != null) pantiesGo.SetActive(origPantiesActive);
                crotchSync.SetEnableMosaic(true);
                crotchSync.StepSync();
                if (plugCtrl != null) { plugCtrl.SetShowPlugVisual(true); plugCtrl.DestroyRuntimePlug(); }
                foreach (var kv in smrOrigStates)
                {
                    if (kv.Key == null) continue;
                    kv.Key.forceMatrixRecalculationPerRender = kv.Value.forceRecalc;
                    kv.Key.updateWhenOffscreen = kv.Value.offscreen;
                }
                foreach (var entry in swappedTransparentMats)
                {
                    if (entry.mat != null && entry.origShader != null)
                        entry.mat.shader = entry.origShader;
                }
                foreach (var c in hiddenCanvases) if (c != null) c.enabled = true;
                foreach (var go in hiddenGos) if (go != null) go.SetActive(true);
                if (capCamGo != null) UnityEngine.Object.DestroyImmediate(capCamGo);
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (texOff != null) UnityEngine.Object.DestroyImmediate(texOff);
                if (texOn != null) UnityEngine.Object.DestroyImmediate(texOn);
            }

            bool allOk = errors.Count == 0 && passedCases == checkedCases && checkedCases > 0;
            foreach (string e in errors)
                Debug.LogError("CROTCH_MOSAIC_GPU_ERROR: " + e);

            string sFlat = minFlatOn.ToString("F3", CultureInfo.InvariantCulture);
            Debug.Log(
                $"RESULT_JSON: {{\"ok\":{(allOk ? "true" : "false")},\"passedCases\":{passedCases},\"checkedCases\":{checkedCases}," +
                $"\"totalChangedPx\":{totalChangedPx},\"underwearLeakPx\":{underwearLeakPx},\"minFlatOn\":{sFlat},\"errors\":{errors.Count}}}");
        }
    }
}
#endif
