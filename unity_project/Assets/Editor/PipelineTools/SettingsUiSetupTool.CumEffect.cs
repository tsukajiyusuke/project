#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRGame.SoftBody;
using VRGame.UI;
using VRProject.Playable;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        public const string CumRootFolder = "Assets/GameCharacters/Common/Cum";
        private const string CumPlayableScenePath = "Assets/Scenes/MilltinaPlayableScene.unity";
        public const string CumGeneratedFolder = "Assets/GameCharacters/Common/Cum/Generated";
        public const string CumMilkFbxPath = "Assets/GameCharacters/Common/Cum/GPZ_Milk.fbx";
        public const string CumMilkMatCapPath = "Assets/GameCharacters/Common/Cum/GPZ_Milk_MatCap.png";
        public const string CumMilkMaterialPath = "Assets/GameCharacters/Common/Cum/GPZ_Milk.mat";
        public const string CumMilkParticleMaterialPath = "Assets/GameCharacters/Common/Cum/GPZ_Milk_Particle.mat";
        public const string CumMilkTrailMaterialPath = "Assets/GameCharacters/Common/Cum/GPZ_Milk_Trail.mat";
        public const string CumViscousDropletMeshPath = "Assets/GameCharacters/Common/Cum/Generated/GPZ_ViscousDroplet.asset";
        public const string CumViscousJetSlugMeshPath = "Assets/GameCharacters/Common/Cum/Generated/GPZ_ViscousJetSlug.asset";
        public const string CumViscousStrandMeshPath = "Assets/GameCharacters/Common/Cum/Generated/GPZ_ViscousStrand.asset";
        public const string CumAnimProfilePath = "Assets/GameCharacters/Common/Cum/GPZ_Cum_AnimProfile.asset";
        public const string CumExecClipPath = "Assets/GameCharacters/Common/Cum/Clips/GPZ_Cum_Exec.anim";
        public const string CumStayClipPath = "Assets/GameCharacters/Common/Cum/Clips/GPZ_Cum_Stay.anim";
        public const string CumClearClipPath = "Assets/GameCharacters/Common/Cum/Clips/GPZ_Cum_Clear.anim";
        public const string CumPartnerPrefabPath = "Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab";
        public const string CumPlugPrefabPath = "Assets/GameCharacters/Common/Plug/GST_HBC_Plug_v01.prefab";

        private static readonly Vector3 GpzMilkFromSocket = new Vector3(0f, -0.004f, 0f);
        private static readonly Vector3 GpzJetBaseFromRetract = new Vector3(0f, 0.0197f, -0.0035f);

        private static readonly (MilltinaNoBraBodyShape shape, string suffix, string prefabPath)[] CumVariantSpecs =
        {
            (MilltinaNoBraBodyShape.NoBra_Big100_Cow100, "Cow100", "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100.prefab"),
            (MilltinaNoBraBodyShape.NoBra_Big100_Cow0, "Cow0", "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow0.prefab"),
            (MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL, "PlusXL", "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100_PlusXL.prefab"),
        };

        /// <summary>
        /// Builds OpenXR-native GPZ_Cum visual assets (URP lilToonTransparent GPZ_Milk.mat,
        /// plug-tip-pivoted GPZ_Jet mesh, 3-variant breast-conformed &amp; 4-bone skinned GPZ_Pool_A/B meshes,
        /// exact GPZ_Cum_Exec/Stay/Clear animation curves), wires PlayableCumEffectController into
        /// MilltinaPlayableScene.unity, and runs full quantitative verification.
        /// Pass -diagnoseOnly true to run verification without modifying assets or scene.
        /// </summary>
        public static void WireAndVerifyCumEffectBatch()
        {
            bool diagnoseOnly = HasBatchArg("-diagnoseOnly", "true");
            try
            {
                GPZCumAnimationProfile profile;
                if (!diagnoseOnly)
                {
                    ConfigureCumImportSettings();
                    Material milkMat = BuildOrUpdateCumMilkMaterial();
                    Material particleMat = BuildOrUpdateCumParticleMaterial(CumMilkParticleMaterialPath, "GPZ_Milk_Particle", isTrailRibbon: false);
                    Material trailMat = BuildOrUpdateCumParticleMaterial(CumMilkTrailMaterialPath, "GPZ_Milk_Trail", isTrailRibbon: true);
                    Mesh jetMesh = BuildPivotedJetMesh();
                    Mesh dropletMesh = BuildViscousDropletMesh();
                    Mesh jetSlugMesh = BuildViscousJetSlugMesh();
                    Mesh strandMesh = BuildViscousStrandMesh();
                    var variantPools = BuildVariantConformedPoolMeshes(out var variantCleavagePatches);
                    var plugSurfacePatch = BuildPlugSurfacePatch();
                    var partnerSubNavelPool = BuildPartnerSubNavelPoolMeshes(out var partnerSurfacePatch);
                    profile = BuildOrUpdateCumAnimProfile(
                        milkMat, particleMat, trailMat, jetMesh, dropletMesh, jetSlugMesh, strandMesh,
                        variantCleavagePatches, plugSurfacePatch, partnerSurfacePatch, variantPools, partnerSubNavelPool);
                }
                else
                {
                    profile = AssetDatabase.LoadAssetAtPath<GPZCumAnimationProfile>(CumAnimProfilePath);
                    if (profile == null)
                        throw new FileNotFoundException("GPZ_Cum_AnimProfile not found (run without -diagnoseOnly first): " + CumAnimProfilePath);
                }

                // Open MilltinaPlayableScene and wire PlayableCumEffectController
                var scene = EditorSceneManager.OpenScene(CumPlayableScenePath, OpenSceneMode.Single);
                var voiceCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableVoiceAndCountdownController>(FindObjectsInactive.Include);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var appCtrl = UnityEngine.Object.FindFirstObjectByType<CharacterAppearanceController>(FindObjectsInactive.Include);
                if (voiceCtrl == null || menuCtrl == null || appCtrl == null)
                    throw new InvalidOperationException("Missing PlayableVoiceAndCountdownController, SettingsMenuController, or CharacterAppearanceController in MilltinaPlayableScene.");

                var cumCtrl = voiceCtrl.GetComponent<PlayableCumEffectController>()
                    ?? UnityEngine.Object.FindFirstObjectByType<PlayableCumEffectController>(FindObjectsInactive.Include);
                if (cumCtrl == null)
                {
                    if (diagnoseOnly)
                        throw new InvalidOperationException("PlayableCumEffectController missing in scene (run without -diagnoseOnly first).");
                    cumCtrl = voiceCtrl.gameObject.AddComponent<PlayableCumEffectController>();
                }

                if (!diagnoseOnly)
                {
                    profile = AssetDatabase.LoadAssetAtPath<GPZCumAnimationProfile>(CumAnimProfilePath);
                    cumCtrl.EditorBindReferences(profile, voiceCtrl, menuCtrl, appCtrl);
                    voiceCtrl.EditorBindCumEffectController(cumCtrl);
                    EditorUtility.SetDirty(cumCtrl);
                    EditorUtility.SetDirty(voiceCtrl);
                    EditorSceneManager.MarkSceneDirty(scene);
                    EditorSceneManager.SaveScene(scene);
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                    profile = AssetDatabase.LoadAssetAtPath<GPZCumAnimationProfile>(CumAnimProfilePath);
                    cumCtrl.EditorBindReferences(profile, voiceCtrl, menuCtrl, appCtrl);
                    Debug.Log($"CUM_EFFECT_WIRE: Wired PlayableCumEffectController + GPZ_Cum_AnimProfile into {CumPlayableScenePath}");
                }

                // Run full 7-part quantitative verification
                VerifyCumEffectInOpenScene(cumCtrl, voiceCtrl, menuCtrl, appCtrl, profile);
            }
            catch (Exception ex)
            {
                Debug.LogError("CUM_EFFECT_ERROR: " + ex);
                throw;
            }
        }

        private static bool HasBatchArg(string key, string expectedVal)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(args[i + 1], expectedVal, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static void EnsureAssetDirectory(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath))
                return;
            string parent = Path.GetDirectoryName(folderPath).Replace('\\', '/');
            string leaf = Path.GetFileName(folderPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
                EnsureAssetDirectory(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        private static void ConfigureCumImportSettings()
        {
            EnsureAssetDirectory(CumRootFolder);
            EnsureAssetDirectory(CumGeneratedFolder);

            var fbxImporter = AssetImporter.GetAtPath(CumMilkFbxPath) as ModelImporter;
            if (fbxImporter == null)
                throw new FileNotFoundException("GPZ_Milk.fbx not found at " + CumMilkFbxPath);

            bool dirty = false;
            if (!fbxImporter.isReadable) { fbxImporter.isReadable = true; dirty = true; }
            if (!fbxImporter.importBlendShapes) { fbxImporter.importBlendShapes = true; dirty = true; }
            if (fbxImporter.materialImportMode != ModelImporterMaterialImportMode.None)
            {
                fbxImporter.materialImportMode = ModelImporterMaterialImportMode.None;
                dirty = true;
            }
            if (dirty)
                fbxImporter.SaveAndReimport();

            var texImporter = AssetImporter.GetAtPath(CumMilkMatCapPath) as TextureImporter;
            if (texImporter == null)
                throw new FileNotFoundException("GPZ_Milk_MatCap.png failed to load.");
            if (!texImporter.sRGBTexture || texImporter.wrapMode != TextureWrapMode.Clamp)
            {
                texImporter.sRGBTexture = true;
                texImporter.wrapMode = TextureWrapMode.Clamp;
                texImporter.SaveAndReimport();
            }

            // Ensure runtime skinned-mesh collision works in Standalone PCVR & Meta Quest 3 builds (not just Unity Editor!)
            string[] readableModelPaths =
            {
                "Assets/GameCharacters/Milltina/Milltina_kisekae.fbx",
                "Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.fbx",
            };
            for (int i = 0; i < readableModelPaths.Length; i++)
            {
                var mi = AssetImporter.GetAtPath(readableModelPaths[i]) as ModelImporter;
                if (mi != null && !mi.isReadable)
                {
                    mi.isReadable = true;
                    mi.SaveAndReimport();
                    Debug.Log($"CUM_EFFECT_IMPORT: Enabled Read/Write (isReadable=true) on {readableModelPaths[i]} for Quest3/PCVR runtime skinned collision.");
                }
            }

            // Ensure Milltina_GPZ_BreastMask.png is CPU-readable for deterministic 1:1 GPU breast-dent tracking on Quest3/PCVR & headless tests!
            const string breastMaskPath = "Assets/GameCharacters/Milltina/Materials/Milltina_GPZ_BreastMask.png";
            var maskImporter = AssetImporter.GetAtPath(breastMaskPath) as TextureImporter;
            if (maskImporter != null && !maskImporter.isReadable)
            {
                maskImporter.isReadable = true;
                maskImporter.SaveAndReimport();
                Debug.Log($"CUM_EFFECT_IMPORT: Enabled Read/Write (isReadable=true) on {breastMaskPath} for Quest3/PCVR GPU breast-dent tracking.");
            }
        }

        private static Material BuildOrUpdateCumMilkMaterial()
        {
            Shader sh = Shader.Find("VRGame/URP/CumMilk");
            if (sh == null || sh.name.Contains("Error"))
                throw new InvalidOperationException("VRGame/URP/CumMilk shader not found for GPZ_Milk.mat.");

            Texture2D matCap = AssetDatabase.LoadAssetAtPath<Texture2D>(CumMilkMatCapPath);
            if (matCap == null)
                throw new FileNotFoundException("GPZ_Milk_MatCap.png failed to load.");

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(CumMilkMaterialPath);
            if (mat == null)
            {
                mat = new Material(sh) { name = "GPZ_Milk" };
                AssetDatabase.CreateAsset(mat, CumMilkMaterialPath);
            }
            else
            {
                mat.shader = sh;
            }

            // Native URP VRGame/URP/CumMilk properties (OpenXR stereo safe, organic radial spread + live plug wrap)
            mat.SetColor("_Color", new Color(0.97f, 0.96f, 0.95f, 0.90f));
            mat.SetColor("_ShadowColor", new Color(0.86f, 0.80f, 0.84f, 1f));
            mat.SetTexture("_MatCapTex", matCap);
            mat.SetColor("_MatCapColor", new Color(0.98f, 0.92f, 0.90f, 1f));
            mat.SetFloat("_MatCapStrength", 0.72f);
            mat.SetColor("_RimColor", Color.white);
            mat.SetFloat("_RimPower", 4.5f);
            mat.SetFloat("_RimStrength", 0.55f);
            mat.SetColor("_RimShadeColor", new Color(0.76f, 0.70f, 0.73f, 1f));
            mat.SetFloat("_RimShadeStrength", 0.25f);
            mat.SetFloat("_SpecStrength", 0.65f);
            mat.SetFloat("_SpecPower", 72f);
            mat.SetFloat("_CumSpread", 1.5f);
            mat.SetFloat("_CumSpreadSoftness", 0.22f);
            mat.SetVector("_CumPlugPush", Vector4.zero);

            mat.renderQueue = 3005;
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            Debug.Log($"CUM_EFFECT_MAT: Built {CumMilkMaterialPath} shader={mat.shader.name} queue={mat.renderQueue} matCap={(mat.GetTexture("_MatCapTex") != null)}");
            return mat;
        }

        private static Material BuildOrUpdateCumParticleMaterial(string assetPath, string matName, bool isTrailRibbon)
        {
            Shader sh = Shader.Find("VRGame/URP/CumLiquidParticle");
            if (sh == null || sh.name.Contains("Error"))
                throw new InvalidOperationException("VRGame/URP/CumLiquidParticle shader not found for " + assetPath);

            Texture2D matCap = AssetDatabase.LoadAssetAtPath<Texture2D>(CumMilkMatCapPath);
            if (matCap == null)
                throw new FileNotFoundException("GPZ_Milk_MatCap.png failed to load.");

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat == null)
            {
                mat = new Material(sh) { name = matName };
                AssetDatabase.CreateAsset(mat, assetPath);
            }
            else
            {
                mat.shader = sh;
            }

            mat.SetColor("_Color", new Color(0.975f, 0.965f, 0.955f, isTrailRibbon ? 0.92f : 0.95f));
            mat.SetColor("_ShadowColor", new Color(0.88f, 0.83f, 0.86f, 1f));
            mat.SetTexture("_MatCapTex", matCap);
            mat.SetColor("_MatCapColor", new Color(0.99f, 0.95f, 0.93f, 1f));
            mat.SetFloat("_MatCapStrength", isTrailRibbon ? 0.80f : 0.86f);
            mat.SetColor("_RimColor", Color.white);
            mat.SetFloat("_RimPower", 5.0f);
            mat.SetFloat("_RimStrength", isTrailRibbon ? 0.50f : 0.42f);
            mat.SetColor("_RimShadeColor", new Color(0.86f, 0.82f, 0.84f, 1f));
            mat.SetFloat("_RimShadeStrength", 0.03f);
            mat.SetFloat("_SpecStrength", 0.85f);
            mat.SetFloat("_SpecPower", 72f);
            mat.SetFloat("_PinpointSpecStrength", 0.74f);
            mat.SetFloat("_PinpointSpecPower", 240f);
            mat.SetFloat("_MeniscusFeather", 0.50f);
            mat.SetFloat("_IsTrailRibbon", isTrailRibbon ? 1f : 0f);
            mat.SetVector("_CumPlugPush", Vector4.zero);
            mat.enableInstancing = !isTrailRibbon;
            mat.renderQueue = 3005;

            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            Debug.Log($"CUM_EFFECT_MAT: Built {assetPath} shader={mat.shader.name} trail={isTrailRibbon} queue={mat.renderQueue} matCap={(mat.GetTexture("_MatCapTex") != null)}");
            return mat;
        }

        private static Mesh BuildViscousDropletMesh()
        {
            // Unit-sized flattened organic 3D teardrop meniscus dome:
            // Local +Y = outward skin normal [0..1], +Z = flow direction (plump leading nose +0.55, tapered tail -0.58), X = [-0.5..+0.5]
            const int rings = 10;
            const int segs = 18;
            var verts = new List<Vector3>(1 + rings * segs);
            var norms = new List<Vector3>(1 + rings * segs);
            var uvs = new List<Vector2>(1 + rings * segs);
            var tris = new List<int>(segs * 3 + (rings - 1) * segs * 6);

            // Apex crown vertex (index 0)
            verts.Add(new Vector3(0f, 1.0f, 0.04f));
            norms.Add(Vector3.up);
            uvs.Add(new Vector2(0.5f, 1.0f));

            for (int r = 1; r <= rings; r++)
            {
                float rFrac = (float)r / rings; // 0 (center) -> 1 (base rim)
                // Broad, flat-crowned cohesive liquid puddle lobe profile so overlapping lobes share matching glossy normals
                // and merge seamlessly into ONE continuous liquid pool instead of separate beads!
                float oneMinusR2 = Mathf.Max(0f, 1f - rFrac * rFrac);
                float h = Mathf.Pow(oneMinusR2, 0.38f);
                float dhdr = rFrac < 0.995f
                    ? (-0.76f * rFrac * Mathf.Pow(Mathf.Max(1e-4f, oneMinusR2), -0.62f))
                    : -2.8f;

                for (int s = 0; s < segs; s++)
                {
                    float u01 = (float)s / segs;
                    float theta = u01 * Mathf.PI * 2f;
                    float cx = Mathf.Cos(theta);
                    float sz = Mathf.Sin(theta);

                    // Soft organic amoeboid contour for natural merged liquid pool silhouette
                    float wobble = 1f + 0.085f * Mathf.Sin(2f * theta + 0.55f) + 0.055f * Mathf.Cos(3f * theta - 0.35f);
                    float zBias = sz >= 0f ? 0.54f : 0.56f;
                    float widthPinch = sz < 0f ? Mathf.Lerp(1f, 0.86f, -sz * rFrac) : 1f;
                    float x = cx * 0.50f * widthPinch * rFrac * wobble;
                    float z = sz * zBias * rFrac * wobble + 0.03f * (1f - rFrac);

                    verts.Add(new Vector3(x, h, z));

                    // Gentle outward meniscus slope so merged lobes keep unified glossy specular highlights without dark rings
                    Vector3 radialOut = new Vector3(cx, 0f, sz);
                    float nRadial = Mathf.Clamp(-dhdr * 0.22f, 0f, 1.35f);
                    Vector3 n = (Vector3.up + radialOut * nRadial).normalized;
                    norms.Add(n);
                    uvs.Add(new Vector2(u01, h));
                }
            }

            // Cap triangles around apex (index 0)
            for (int s = 0; s < segs; s++)
            {
                int next = (s + 1) % segs;
                tris.Add(0);
                tris.Add(1 + next);
                tris.Add(1 + s);
            }

            // Ring quads
            for (int r = 1; r < rings; r++)
            {
                int rowA = 1 + (r - 1) * segs;
                int rowB = 1 + r * segs;
                for (int s = 0; s < segs; s++)
                {
                    int next = (s + 1) % segs;
                    int a0 = rowA + s;
                    int a1 = rowA + next;
                    int b0 = rowB + s;
                    int b1 = rowB + next;
                    tris.Add(a0); tris.Add(a1); tris.Add(b1);
                    tris.Add(a0); tris.Add(b1); tris.Add(b0);
                }
            }

            Mesh mesh = new Mesh { name = "GPZ_ViscousDroplet" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();

            SaveOrReplaceMeshAsset(mesh, CumViscousDropletMeshPath);
            Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(CumViscousDropletMeshPath);
            Debug.Log($"CUM_EFFECT_MESH: Built {CumViscousDropletMeshPath} verts={saved.vertexCount} tris={saved.triangles.Length / 3} bounds={saved.bounds}");
            return saved;
        }

        private static Mesh BuildViscousStrandMesh()
        {
            // Unit-length pinched hourglass viscous filament (local Z in [-0.5..+0.5], sticky flared ends, slender center waist, subtle -Y gravity catenary)
            const int lenSteps = 12;
            const int radSegs = 10;
            var verts = new List<Vector3>((lenSteps + 1) * radSegs);
            var norms = new List<Vector3>((lenSteps + 1) * radSegs);
            var uvs = new List<Vector2>((lenSteps + 1) * radSegs);
            var tris = new List<int>(lenSteps * radSegs * 6);

            for (int iz = 0; iz <= lenSteps; iz++)
            {
                float t = (float)iz / lenSteps; // 0..1 along strand
                float z = t - 0.5f;
                float uSym = Mathf.Abs(2f * t - 1f); // 0 at center waist -> 1 at both attachment ends
                float rad = 0.26f + 0.74f * Mathf.Pow(uSym, 1.55f); // diameter = 1.0 when startSize3D = diameter
                float sagY = -0.055f * (1f - uSym * uSym); // subtle natural gravity catenary sag
                float uvH = 0.56f + 0.44f * Mathf.Sin(t * Mathf.PI);

                for (int s = 0; s < radSegs; s++)
                {
                    float ang = ((float)s / radSegs) * Mathf.PI * 2f;
                    float cx = Mathf.Cos(ang);
                    float sy = Mathf.Sin(ang);
                    verts.Add(new Vector3(cx * rad * 0.5f, sy * rad * 0.5f + sagY, z));
                    norms.Add(new Vector3(cx, sy, 0f).normalized);
                    uvs.Add(new Vector2(t, uvH));
                }
            }

            for (int iz = 0; iz < lenSteps; iz++)
            {
                int rowA = iz * radSegs;
                int rowB = (iz + 1) * radSegs;
                for (int s = 0; s < radSegs; s++)
                {
                    int next = (s + 1) % radSegs;
                    int a0 = rowA + s;
                    int a1 = rowA + next;
                    int b0 = rowB + s;
                    int b1 = rowB + next;
                    tris.Add(a0); tris.Add(b1); tris.Add(a1);
                    tris.Add(a0); tris.Add(b0); tris.Add(b1);
                }
            }

            Mesh mesh = new Mesh { name = "GPZ_ViscousStrand" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            SaveOrReplaceMeshAsset(mesh, CumViscousStrandMeshPath);
            Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(CumViscousStrandMeshPath);
            Debug.Log($"CUM_EFFECT_MESH: Built {CumViscousStrandMeshPath} verts={saved.vertexCount} tris={saved.triangles.Length / 3} bounds={saved.bounds}");
            return saved;
        }

        private static Mesh BuildViscousJetSlugMesh()
        {
            // 360-degree rounded elongated 3D teardrop liquid slug along local +Z (bulbous leading head at +0.5, sleek tapering tail at -0.5)
            const int lenSteps = 12;
            const int radSegs = 12;
            var verts = new List<Vector3>((lenSteps + 1) * radSegs);
            var norms = new List<Vector3>((lenSteps + 1) * radSegs);
            var uvs = new List<Vector2>((lenSteps + 1) * radSegs);
            var tris = new List<int>(lenSteps * radSegs * 6);

            for (int iz = 0; iz <= lenSteps; iz++)
            {
                float t = (float)iz / lenSteps; // 0 = rear tail (-0.5) -> 1 = rounded leading head (+0.5)
                float z = t - 0.5f;
                // Teardrop profile: slender tail tapering smoothly to a plump rounded leading droplet head
                float profileR = Mathf.Sin(Mathf.Pow(t, 0.70f) * Mathf.PI);
                float rad = Mathf.Max(0.01f, 0.50f * profileR * (0.65f + 0.45f * t));
                float uvH = 0.78f + 0.22f * profileR;

                for (int s = 0; s < radSegs; s++)
                {
                    float ang = ((float)s / radSegs) * Mathf.PI * 2f;
                    float cx = Mathf.Cos(ang);
                    float sy = Mathf.Sin(ang);
                    verts.Add(new Vector3(cx * rad, sy * rad, z));
                    norms.Add(new Vector3(cx, sy, (t - 0.5f) * 0.6f).normalized);
                    uvs.Add(new Vector2((float)s / radSegs, uvH));
                }
            }

            for (int iz = 0; iz < lenSteps; iz++)
            {
                int rowA = iz * radSegs;
                int rowB = (iz + 1) * radSegs;
                for (int s = 0; s < radSegs; s++)
                {
                    int next = (s + 1) % radSegs;
                    int a0 = rowA + s;
                    int a1 = rowA + next;
                    int b0 = rowB + s;
                    int b1 = rowB + next;
                    tris.Add(a0); tris.Add(b1); tris.Add(a1);
                    tris.Add(a0); tris.Add(b0); tris.Add(b1);
                }
            }

            Mesh mesh = new Mesh { name = "GPZ_ViscousJetSlug" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            SaveOrReplaceMeshAsset(mesh, CumViscousJetSlugMeshPath);
            Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(CumViscousJetSlugMeshPath);
            Debug.Log($"CUM_EFFECT_MESH: Built {CumViscousJetSlugMeshPath} verts={saved.vertexCount} tris={saved.triangles.Length / 3} bounds={saved.bounds}");
            return saved;
        }

        private static Mesh BuildPivotedJetMesh()
        {
            GameObject fbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CumMilkFbxPath);
            if (fbxPrefab == null)
                throw new FileNotFoundException("GPZ_Milk.fbx prefab failed to load.");

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(fbxPrefab);
            try
            {
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                inst.transform.localScale = Vector3.one;

                SkinnedMeshRenderer jetSmr = FindNamedChildSmr(inst, "GPZ_Jet");
                if (jetSmr == null || jetSmr.sharedMesh == null)
                    throw new InvalidOperationException("GPZ_Jet SkinnedMeshRenderer not found inside GPZ_Milk.fbx.");

                Mesh srcMesh = jetSmr.sharedMesh;
                int vCount = srcMesh.vertexCount;
                int idxRetract = srcMesh.GetBlendShapeIndex("Retract");
                int idxDroop = srcMesh.GetBlendShapeIndex("Droop");
                if (idxRetract < 0)
                    throw new InvalidOperationException("GPZ_Jet missing Retract BlendShape.");

                // Compute world-space rest vertices and nozzle origin (matching GPZPlugin.Cum.cs JetHide + JetBaseFromRetract)
                Matrix4x4 l2w = jetSmr.transform.localToWorldMatrix;
                Vector3[] srcVerts = srcMesh.vertices;
                Vector3[] srcNormals = srcMesh.normals;
                Vector4[] srcTangents = srcMesh.tangents;

                Vector3[] dvRetract = new Vector3[vCount];
                Vector3[] dnDummy = new Vector3[vCount];
                Vector3[] dtDummy = new Vector3[vCount];
                srcMesh.GetBlendShapeFrameVertices(idxRetract, srcMesh.GetBlendShapeFrameCount(idxRetract) - 1, dvRetract, dnDummy, dtDummy);

                Vector3 hideLocal = Vector3.zero;
                for (int i = 0; i < vCount; i++)
                    hideLocal += srcVerts[i] + dvRetract[i];
                hideLocal /= Mathf.Max(1, vCount);

                Vector3 nozzleWorld = l2w.MultiplyPoint3x4(hideLocal) + inst.transform.TransformVector(GpzJetBaseFromRetract);

                // Measure natural emission axis (+forward) from nozzle to rest jet centroid
                Vector3 restCentroidW = Vector3.zero;
                for (int i = 0; i < vCount; i++)
                    restCentroidW += l2w.MultiplyPoint3x4(srcVerts[i]);
                restCentroidW /= Mathf.Max(1, vCount);

                Vector3 jetForwardW = restCentroidW - nozzleWorld;
                if (jetForwardW.sqrMagnitude < 1e-6f)
                    jetForwardW = Vector3.up;
                jetForwardW.Normalize();

                // Measure Droop direction so local -Y matches gravity droop
                Vector3 droopDirW = Vector3.down;
                if (idxDroop >= 0)
                {
                    Vector3[] dvDroop = new Vector3[vCount];
                    srcMesh.GetBlendShapeFrameVertices(idxDroop, srcMesh.GetBlendShapeFrameCount(idxDroop) - 1, dvDroop, dnDummy, dtDummy);
                    Vector3 meanDroopW = Vector3.zero;
                    for (int i = 0; i < vCount; i++)
                        meanDroopW += l2w.MultiplyVector(dvDroop[i]);
                    meanDroopW /= Mathf.Max(1, vCount);
                    if (meanDroopW.sqrMagnitude > 1e-8f)
                        droopDirW = meanDroopW.normalized;
                }

                // Orthonormal nozzle frame: +Z = jetForwardW, -Y = droopDirW (projected perp to +Z)
                Vector3 jetUpW = -droopDirW - jetForwardW * Vector3.Dot(-droopDirW, jetForwardW);
                if (jetUpW.sqrMagnitude < 1e-6f)
                {
                    jetUpW = Vector3.up - jetForwardW * Vector3.Dot(Vector3.up, jetForwardW);
                    if (jetUpW.sqrMagnitude < 1e-6f)
                        jetUpW = Vector3.forward - jetForwardW * Vector3.Dot(Vector3.forward, jetForwardW);
                }
                jetUpW.Normalize();
                Quaternion nozzleRot = Quaternion.LookRotation(jetForwardW, jetUpW);
                Matrix4x4 worldToNozzle = Matrix4x4.TRS(nozzleWorld, nozzleRot, Vector3.one).inverse;
                Matrix4x4 srcToNozzle = worldToNozzle * l2w;

                Mesh outMesh = new Mesh { name = "GPZ_Jet_Pivoted" };
                Vector3[] dstVerts = new Vector3[vCount];
                for (int i = 0; i < vCount; i++)
                    dstVerts[i] = srcToNozzle.MultiplyPoint3x4(srcVerts[i]);
                outMesh.vertices = dstVerts;

                if (srcNormals != null && srcNormals.Length == vCount)
                {
                    Vector3[] dstNormals = new Vector3[vCount];
                    for (int i = 0; i < vCount; i++)
                        dstNormals[i] = srcToNozzle.MultiplyVector(srcNormals[i]).normalized;
                    outMesh.normals = dstNormals;
                }
                if (srcTangents != null && srcTangents.Length == vCount)
                {
                    Vector4[] dstTangents = new Vector4[vCount];
                    for (int i = 0; i < vCount; i++)
                    {
                        Vector3 nt = srcToNozzle.MultiplyVector(new Vector3(srcTangents[i].x, srcTangents[i].y, srcTangents[i].z)).normalized;
                        dstTangents[i] = new Vector4(nt.x, nt.y, nt.z, srcTangents[i].w);
                    }
                    outMesh.tangents = dstTangents;
                }
                outMesh.uv = srcMesh.uv;
                // Populate uv2 = (0,0) so VRGame/URP/CumMilk renders 100% of GPZ_Jet cleanly
                outMesh.uv2 = new Vector2[vCount];
                outMesh.subMeshCount = srcMesh.subMeshCount;
                for (int sm = 0; sm < srcMesh.subMeshCount; sm++)
                    outMesh.SetTriangles(srcMesh.GetTriangles(sm), sm);

                // Transform all BlendShapes into nozzle space
                for (int s = 0; s < srcMesh.blendShapeCount; s++)
                {
                    string bsName = srcMesh.GetBlendShapeName(s);
                    int fc = srcMesh.GetBlendShapeFrameCount(s);
                    for (int fr = 0; fr < fc; fr++)
                    {
                        float fw = srcMesh.GetBlendShapeFrameWeight(s, fr);
                        Vector3[] sv = new Vector3[vCount];
                        Vector3[] sn = new Vector3[vCount];
                        Vector3[] st = new Vector3[vCount];
                        srcMesh.GetBlendShapeFrameVertices(s, fr, sv, sn, st);
                        for (int i = 0; i < vCount; i++)
                        {
                            sv[i] = srcToNozzle.MultiplyVector(sv[i]);
                            sn[i] = srcToNozzle.MultiplyVector(sn[i]);
                            st[i] = srcToNozzle.MultiplyVector(st[i]);
                        }
                        outMesh.AddBlendShapeFrame(bsName, fw, sv, sn, st);
                    }
                }

                // Single root bone skinning so SkinnedMeshRenderer drives BlendShapes cleanly
                var bw = new BoneWeight[vCount];
                for (int i = 0; i < vCount; i++)
                    bw[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
                outMesh.boneWeights = bw;
                outMesh.bindposes = new[] { Matrix4x4.identity };
                outMesh.RecalculateBounds();

                string assetPath = $"{CumGeneratedFolder}/GPZ_Jet_Pivoted.asset";
                SaveOrReplaceMeshAsset(outMesh, assetPath);
                Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
                Bounds b = saved.bounds;
                Debug.Log($"CUM_EFFECT_JET: Built {assetPath} verts={saved.vertexCount} shapes={saved.blendShapeCount} boundsMin=({b.min.x:F3},{b.min.y:F3},{b.min.z:F3}) boundsMax=({b.max.x:F3},{b.max.y:F3},{b.max.z:F3})");
                return saved;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        private static GPZCumAnimationProfile.VariantPoolSet[] BuildVariantConformedPoolMeshes(
            out GPZCumAnimationProfile.VariantCleavagePatchPair[] cleavagePatchPairs)
        {
            GameObject fbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CumMilkFbxPath);
            if (fbxPrefab == null)
                throw new FileNotFoundException("GPZ_Milk.fbx prefab failed to load.");

            var results = new GPZCumAnimationProfile.VariantPoolSet[CumVariantSpecs.Length];
            cleavagePatchPairs = new GPZCumAnimationProfile.VariantCleavagePatchPair[CumVariantSpecs.Length];

            for (int vi = 0; vi < CumVariantSpecs.Length; vi++)
            {
                var spec = CumVariantSpecs[vi];
                GameObject varPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(spec.prefabPath);
                if (varPrefab == null)
                    throw new FileNotFoundException("Body variant prefab not found: " + spec.prefabPath);

                GameObject charInst = (GameObject)PrefabUtility.InstantiatePrefab(varPrefab);
                GameObject milkInst = (GameObject)PrefabUtility.InstantiatePrefab(fbxPrefab);
                try
                {
                    charInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    charInst.transform.localScale = Vector3.one;

                    var sb = charInst.GetComponent<SoftBodyBreastController>() ?? charInst.GetComponentInChildren<SoftBodyBreastController>(true);
                    var gpz = charInst.GetComponent<GPZOpenXRContactBridge>() ?? charInst.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    SkinnedMeshRenderer bodySmr = FindMilltinaBodySmr(charInst);
                    if (bodySmr == null || bodySmr.sharedMesh == null || sb == null || sb.chestBone == null)
                        throw new InvalidOperationException("Missing Milltina_body SMR or SoftBodyBreastController on " + spec.prefabPath);

                    // Calibrate cleavage socket on this body variant's exact rest mesh
                    Transform chest = sb.chestBone;
                    Vector3 socketWorld;
                    if (gpz != null)
                    {
                        gpz.CalibrateCleavageSockets(true);
                        socketWorld = chest.TransformPoint(gpz.CalibratedNormalSocketChest);
                    }
                    else
                    {
                        socketWorld = chest.position + charInst.transform.forward * 0.11f;
                    }

                    // Estimate chest scale relative to GPZ reference avatar (Chest Y ~ 1.0m -> scale ~ 1.0)
                    float chestHeight = Mathf.Max(0.5f, charInst.transform.InverseTransformPoint(chest.position).y);
                    float chestScale = Mathf.Clamp(chestHeight / 0.98f, 0.72f, 1.25f);

                    // Compute exact UPPER CLEAVAGE ROOT (胸の谷間の上部分の付け根) from Milltina's actual breast-weighted mesh!
                    Vector3 breastMidW = (sb.breastLeft != null && sb.breastRight != null)
                        ? 0.5f * (sb.breastLeft.position + sb.breastRight.position)
                        : socketWorld;

                    Animator charAnim = charInst.GetComponent<Animator>() ?? charInst.GetComponentInChildren<Animator>(true);
                    Transform neckBone = (charAnim != null && charAnim.isHuman) ? charAnim.GetBoneTransform(HumanBodyBones.Neck) : null;
                    float neckLimitY = neckBone != null ? neckBone.position.y - 0.035f : breastMidW.y + 0.145f;

                    // Place GPZ_Milk initially at origin with chestScale, then align pool centroid onto upper cleavage root!
                    milkInst.transform.SetPositionAndRotation(Vector3.zero, charInst.transform.rotation);
                    milkInst.transform.localScale = Vector3.one * chestScale;

                    // Bake Milltina_body rest mesh in world space for exact surface conform + 4-bone transfer
                    Mesh bakedBody = new Mesh();
                    Vector3[] bodyWorldVerts;
                    Vector3[] bodyWorldNormals;
                    BoneWeight[] bodyBoneWeights = bodySmr.sharedMesh.boneWeights;
                    Transform[] bodyBones = bodySmr.bones;
                    try
                    {
                        bodySmr.BakeMesh(bakedBody, true);
                        Matrix4x4 bodyL2w = bodySmr.transform.localToWorldMatrix;
                        Vector3[] bv = bakedBody.vertices;
                        Vector3[] bn = bakedBody.normals;
                        bodyWorldVerts = new Vector3[bv.Length];
                        bodyWorldNormals = new Vector3[bv.Length];
                        for (int i = 0; i < bv.Length; i++)
                        {
                            bodyWorldVerts[i] = bodyL2w.MultiplyPoint3x4(bv[i]);
                            bodyWorldNormals[i] = (bn != null && bn.Length == bv.Length)
                                ? bodyL2w.MultiplyVector(bn[i]).normalized
                                : Vector3.forward;
                        }
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(bakedBody);
                    }

                    // Measure top edge of breast-weighted midline skin to locate exact upper cleavage root!
                    var breastBoneIdxSet = new HashSet<int>();
                    for (int bi = 0; bi < bodyBones.Length; bi++)
                    {
                        if (bodyBones[bi] != null && bodyBones[bi].name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0)
                            breastBoneIdxSet.Add(bi);
                    }
                    float topBreastRootY = breastMidW.y + 0.075f;
                    bool foundBreastTop = false;
                    for (int i = 0; i < bodyWorldVerts.Length; i++)
                    {
                        Vector3 vW = bodyWorldVerts[i];
                        if (Mathf.Abs(vW.x - breastMidW.x) > 0.055f || vW.z < chest.position.z + 0.03f || vW.y > neckLimitY)
                            continue;
                        BoneWeight bw = bodyBoneWeights[i];
                        float breastW =
                            (breastBoneIdxSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                            (breastBoneIdxSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                            (breastBoneIdxSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                            (breastBoneIdxSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (breastW >= 0.15f)
                        {
                            if (!foundBreastTop || vW.y > topBreastRootY)
                            {
                                topBreastRootY = vW.y;
                                foundBreastTop = true;
                            }
                        }
                    }
                    float upperCleavageY = Mathf.Min(neckLimitY - 0.020f, Mathf.Lerp(breastMidW.y, topBreastRootY, 0.78f));
                    Vector3 cleavageAimW = new Vector3(breastMidW.x, upperCleavageY, Mathf.Max(socketWorld.z, breastMidW.z + 0.08f));

                    // Restrict candidate body vertices strictly to chest/upper-breast front region (excludes Neck/Head!)
                    var bodyRegionIndices = new List<int>(4096);
                    float maxChestY = neckLimitY;
                    float minChestY = breastMidW.y - 0.08f;
                    Bounds chestRegion = new Bounds(new Vector3(breastMidW.x, upperCleavageY, breastMidW.z + 0.06f), new Vector3(0.34f, 0.26f, 0.28f));
                    for (int i = 0; i < bodyWorldVerts.Length; i++)
                    {
                        Vector3 bw = bodyWorldVerts[i];
                        if (bw.y >= minChestY && bw.y <= maxChestY && bw.z >= chest.position.z && chestRegion.Contains(bw))
                            bodyRegionIndices.Add(i);
                    }
                    if (bodyRegionIndices.Count < 50)
                    {
                        for (int i = 0; i < bodyWorldVerts.Length; i++)
                            bodyRegionIndices.Add(i);
                    }

                    SkinnedMeshRenderer poolASmr = FindNamedChildSmr(milkInst, "GPZ_Pool_A");
                    SkinnedMeshRenderer poolBSmr = FindNamedChildSmr(milkInst, "GPZ_Pool_B");
                    if (poolASmr == null || poolBSmr == null)
                        throw new InvalidOperationException("GPZ_Pool_A or GPZ_Pool_B missing inside GPZ_Milk.fbx.");

                    // Align GPZ_Pool_A/B centroid in ALL 3 axes directly onto Milltina's upper cleavage root!
                    Vector3 poolCenterW = ComputeCombinedBoundsCenter(poolASmr, poolBSmr);
                    int nearestCenterIdx = FindNearestVertexIndex(cleavageAimW, bodyWorldVerts, bodyRegionIndices);
                    Vector3 targetFrontW = bodyWorldVerts[nearestCenterIdx];
                    Vector3 fullShift = new Vector3(breastMidW.x - poolCenterW.x, targetFrontW.y - poolCenterW.y, targetFrontW.z - poolCenterW.z);
                    milkInst.transform.position += fullShift;

                    Debug.Log($"CUM_EFFECT_UPPER_CLEAVAGE: Variant={spec.suffix} breastMidY={breastMidW.y:F3} topBreastRootY={topBreastRootY:F3} upperCleavageY={upperCleavageY:F3} targetFront={targetFrontW} neckLimY={neckLimitY:F3}");

                    string pathA = $"{CumGeneratedFolder}/GPZ_PoolA_{spec.suffix}.asset";
                    string pathB = $"{CumGeneratedFolder}/GPZ_PoolB_{spec.suffix}.asset";

                    Mesh meshA = BuildConformedSkinnedPoolMesh(
                        poolASmr, charInst.transform, bodyWorldVerts, bodyWorldNormals, bodyBoneWeights, bodyBones,
                        bodyRegionIndices, $"GPZ_PoolA_{spec.suffix}", pathA, out string[] bonesA, out float minClearA, out float maxClearA);
                    Mesh meshB = BuildConformedSkinnedPoolMesh(
                        poolBSmr, charInst.transform, bodyWorldVerts, bodyWorldNormals, bodyBoneWeights, bodyBones,
                        bodyRegionIndices, $"GPZ_PoolB_{spec.suffix}", pathB, out string[] bonesB, out float minClearB, out float maxClearB);

                    results[vi] = new GPZCumAnimationProfile.VariantPoolSet
                    {
                        bodyShape = spec.shape,
                        poolAMesh = meshA,
                        poolABoneNames = bonesA,
                        poolARootBoneName = chest.name,
                        poolBMesh = meshB,
                        poolBBoneNames = bonesB,
                        poolBRootBoneName = chest.name,
                    };

                    Debug.Log($"CUM_EFFECT_POOL: Variant={spec.suffix} PoolA(verts={meshA.vertexCount},bones={bonesA.Length},clr={minClearA * 1000f:F1}..{maxClearA * 1000f:F1}mm) PoolB(verts={meshB.vertexCount},bones={bonesB.Length},clr={minClearB * 1000f:F1}..{maxClearB * 1000f:F1}mm)");

                    // Build STRICT separated Left & Right inner-breast cleavage wall patches (4-bone exact vertex snap, ZERO cross-valley gap bridging!)
                    float halfCleavageW = spec.shape == MilltinaNoBraBodyShape.NoBra_Big100_Cow0 ? 0.052f
                        : (spec.shape == MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL ? 0.065f : 0.058f);
                    var leftPatch = BuildBreastCleavageHalfPatch(
                        spec.shape, $"{spec.suffix}_LeftCleavage", true,
                        sb.breastLeft, chest, breastMidW, upperCleavageY, halfCleavageW,
                        bodyWorldVerts, bodyWorldNormals, bodyBoneWeights, bodyBones);
                    var rightPatch = BuildBreastCleavageHalfPatch(
                        spec.shape, $"{spec.suffix}_RightCleavage", false,
                        sb.breastRight, chest, breastMidW, upperCleavageY, halfCleavageW,
                        bodyWorldVerts, bodyWorldNormals, bodyBoneWeights, bodyBones);
                    cleavagePatchPairs[vi] = new GPZCumAnimationProfile.VariantCleavagePatchPair
                    {
                        bodyShape = spec.shape,
                        leftBreastCleavage = leftPatch,
                        rightBreastCleavage = rightPatch,
                    };
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(milkInst);
                    UnityEngine.Object.DestroyImmediate(charInst);
                }
            }

            return results;
        }

        private static GPZCumAnimationProfile.VariantPoolSet BuildPartnerSubNavelPoolMeshes(
            out GPZCumAnimationProfile.ViscousSurfacePatch partnerSurfacePatch)
        {
            GameObject fbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CumMilkFbxPath);
            GameObject partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CumPartnerPrefabPath);
            if (fbxPrefab == null)
                throw new FileNotFoundException("GPZ_Milk.fbx prefab failed to load.");
            if (partnerPrefab == null)
                throw new FileNotFoundException("Partner prefab not found: " + CumPartnerPrefabPath);

            GameObject partnerInst = (GameObject)PrefabUtility.InstantiatePrefab(partnerPrefab);
            GameObject milkInst = (GameObject)PrefabUtility.InstantiatePrefab(fbxPrefab);
            try
            {
                partnerInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                partnerInst.transform.localScale = Vector3.one;

                Animator pAnim = partnerInst.GetComponent<Animator>() ?? partnerInst.GetComponentInChildren<Animator>(true);
                Transform pHips = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.Hips) : null;
                Transform pSpine = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.Spine) : null;
                SkinnedMeshRenderer partnerSmr = FindMilltinaBodySmr(partnerInst);
                if (partnerSmr == null || partnerSmr.sharedMesh == null || pHips == null)
                    throw new InvalidOperationException("Missing body SMR or Hips bone on partner prefab: " + CumPartnerPrefabPath);

                Vector3 hipsW = pHips.position;
                Vector3 spineW = pSpine != null ? pSpine.position : (hipsW + Vector3.up * 0.14f);
                // Anatomically below the partner's navel (lower abdomen strictly above thigh crease so leg spread never stretches pool!)
                float subNavelY = Mathf.Lerp(hipsW.y, spineW.y, 0.50f);

                // Detect partner's TRUE native anatomical forward via LeftFoot -> LeftToes (matches SupinePartnerPlacementTool.cs L434-440!
                // Superhero_Male_HeadlessNoShorts_v02 faces -Z in its native upright prefab, NOT +Z!)
                Vector3 natFwd = Vector3.forward;
                Transform pFootL = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
                Transform pToesL = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.LeftToes) : null;
                if (pFootL != null && pToesL != null)
                {
                    Vector3 ft = pToesL.position - pFootL.position;
                    ft.y = 0f;
                    if (ft.sqrMagnitude > 1e-6f)
                        natFwd = ft.normalized;
                }
                Vector3 natRight = Vector3.Cross(Vector3.up, natFwd);
                if (natRight.sqrMagnitude > 1e-6f) natRight.Normalize();
                else natRight = Vector3.right;

                Mesh bakedPartner = new Mesh();
                Vector3[] partnerWorldVerts;
                Vector3[] partnerWorldNormals;
                BoneWeight[] partnerBoneWeights = partnerSmr.sharedMesh.boneWeights;
                Transform[] partnerBones = partnerSmr.bones;
                try
                {
                    partnerSmr.BakeMesh(bakedPartner, true);
                    Matrix4x4 pL2w = partnerSmr.transform.localToWorldMatrix;
                    Vector3[] pv = bakedPartner.vertices;
                    Vector3[] pn = bakedPartner.normals;
                    partnerWorldVerts = new Vector3[pv.Length];
                    partnerWorldNormals = new Vector3[pv.Length];
                    for (int i = 0; i < pv.Length; i++)
                    {
                        partnerWorldVerts[i] = pL2w.MultiplyPoint3x4(pv[i]);
                        partnerWorldNormals[i] = (pn != null && pn.Length == pv.Length)
                            ? pL2w.MultiplyVector(pn[i]).normalized
                            : natFwd;
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(bakedPartner);
                }

                // Restrict candidate vertices strictly to FRONT torso/abdomen (pelvis/spine only; exclude back & thigh/leg/arm bones!)
                var legOrLimbBoneIdx = new HashSet<int>();
                for (int bi = 0; bi < partnerBones.Length; bi++)
                {
                    if (partnerBones[bi] == null) continue;
                    string bn = partnerBones[bi].name;
                    if (bn.IndexOf("thigh", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        bn.IndexOf("calf", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        bn.IndexOf("leg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        bn.IndexOf("arm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        bn.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        legOrLimbBoneIdx.Add(bi);
                    }
                }

                var bellyIndices = new List<int>(2048);
                Bounds bellyBounds = new Bounds(
                    new Vector3(hipsW.x, subNavelY + 0.02f, hipsW.z) + natFwd * 0.10f,
                    new Vector3(0.28f, 0.24f, 0.26f));
                for (int i = 0; i < partnerWorldVerts.Length; i++)
                {
                    Vector3 v = partnerWorldVerts[i];
                    float fwdDot = Vector3.Dot(v - hipsW, natFwd);
                    float nrmDot = Vector3.Dot(partnerWorldNormals[i], natFwd);
                    if (v.y < hipsW.y + 0.01f || fwdDot < 0.02f || nrmDot < 0.20f || !bellyBounds.Contains(v))
                        continue;
                    BoneWeight bw = partnerBoneWeights[i];
                    float limbW =
                        (legOrLimbBoneIdx.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                        (legOrLimbBoneIdx.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                        (legOrLimbBoneIdx.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                        (legOrLimbBoneIdx.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (limbW < 0.05f)
                        bellyIndices.Add(i);
                }
                if (bellyIndices.Count < 30)
                    throw new InvalidOperationException($"Partner front sub-navel abdomen vertices too few ({bellyIndices.Count}) along natFwd={natFwd}.");

                Vector3 subNavelAimW = new Vector3(hipsW.x, subNavelY, hipsW.z) + natFwd * 0.25f;
                int bellyCenterIdx = FindNearestVertexIndex(subNavelAimW, partnerWorldVerts, bellyIndices);
                Vector3 targetBellyW = partnerWorldVerts[bellyCenterIdx];
                float frontDot = Vector3.Dot(targetBellyW - hipsW, natFwd);
                if (frontDot < 0.05f)
                    throw new InvalidOperationException($"Partner targetBellyW={targetBellyW} is not on front abdomen (frontDot={frontDot:F3} along natFwd={natFwd}).");

                // Orient GPZ_Milk (+Z front) to face outward along partner's true front natFwd (becomes world +Y when supine!)
                milkInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.LookRotation(natFwd, Vector3.up));
                milkInst.transform.localScale = Vector3.one * 0.95f;

                SkinnedMeshRenderer poolASmr = FindNamedChildSmr(milkInst, "GPZ_Pool_A");
                SkinnedMeshRenderer poolBSmr = FindNamedChildSmr(milkInst, "GPZ_Pool_B");
                if (poolASmr == null || poolBSmr == null)
                    throw new InvalidOperationException("GPZ_Pool_A or GPZ_Pool_B missing inside GPZ_Milk.fbx.");

                Vector3 poolCenterW = ComputeCombinedBoundsCenter(poolASmr, poolBSmr);
                Vector3 targetMidW = targetBellyW - natRight * Vector3.Dot(targetBellyW - hipsW, natRight);
                Vector3 shift = targetMidW - poolCenterW;
                milkInst.transform.position += shift;

                string pathA = $"{CumGeneratedFolder}/GPZ_PoolA_PartnerSubNavel.asset";
                string pathB = $"{CumGeneratedFolder}/GPZ_PoolB_PartnerSubNavel.asset";

                Mesh meshA = BuildConformedSkinnedPoolMesh(
                    poolASmr, partnerInst.transform, partnerWorldVerts, partnerWorldNormals, partnerBoneWeights, partnerBones,
                    bellyIndices, "GPZ_PoolA_PartnerSubNavel", pathA, out string[] bonesA, out float minClearA, out float maxClearA);
                Mesh meshB = BuildConformedSkinnedPoolMesh(
                    poolBSmr, partnerInst.transform, partnerWorldVerts, partnerWorldNormals, partnerBoneWeights, partnerBones,
                    bellyIndices, "GPZ_PoolB_PartnerSubNavel", pathB, out string[] bonesB, out float minClearB, out float maxClearB);

                Debug.Log($"CUM_EFFECT_PARTNER_POOL: natFwd={natFwd} frontDot={frontDot:F3}m hips={hipsW} spine={spineW} subNavelY={subNavelY:F3} targetBelly={targetBellyW} bellyVerts={bellyIndices.Count} PoolA(verts={meshA.vertexCount},bones={string.Join(",", bonesA)},clr={minClearA * 1000f:F1}..{maxClearA * 1000f:F1}mm) PoolB(verts={meshB.vertexCount},bones={string.Join(",", bonesB)})");

                // Build exact 4-bone 12x12 ViscousSurfacePatch on Partner's front sub-navel abdomen (natFwd side!)
                float pMinV = hipsW.y + 0.012f;
                float pMaxV = spineW.y + 0.055f;
                float pImpactV = Mathf.Clamp(Mathf.InverseLerp(pMinV, pMaxV, subNavelY), 0.30f, 0.70f);
                partnerSurfacePatch = BuildSurfacePatchFromRegion(
                    MilltinaNoBraBodyShape.NoBra_Big100_Cow100,
                    "PartnerSubNavel",
                    12, 12,
                    new Vector3(hipsW.x, 0f, hipsW.z),
                    natRight,
                    Vector3.up,
                    natFwd,
                    -0.085f, 0.085f,
                    pMinV, pMaxV,
                    new Vector2(0.50f, pImpactV),
                    new Vector2(0.32f, 0.24f),
                    partnerWorldVerts, partnerWorldNormals, partnerBoneWeights, partnerBones,
                    bellyIndices, pHips);

                return new GPZCumAnimationProfile.VariantPoolSet
                {
                    bodyShape = MilltinaNoBraBodyShape.NoBra_Big100_Cow100,
                    poolAMesh = meshA,
                    poolABoneNames = bonesA,
                    poolARootBoneName = pHips.name,
                    poolBMesh = meshB,
                    poolBBoneNames = bonesB,
                    poolBRootBoneName = pHips.name,
                };
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(milkInst);
                UnityEngine.Object.DestroyImmediate(partnerInst);
            }
        }

        private static Mesh BuildConformedSkinnedPoolMesh(
            SkinnedMeshRenderer poolSmr,
            Transform charRoot,
            Vector3[] bodyWorldVerts,
            Vector3[] bodyWorldNormals,
            BoneWeight[] bodyBoneWeights,
            Transform[] bodyBones,
            List<int> bodyRegionIndices,
            string meshName,
            string assetPath,
            out string[] usedBoneNames,
            out float minClearanceM,
            out float maxClearanceM)
        {
            Mesh srcMesh = poolSmr.sharedMesh;
            int vCount = srcMesh.vertexCount;

            // Bake rest pose vertices of pool in world space
            Mesh bakedPool = new Mesh();
            Vector3[] poolWorldVerts;
            Vector3[] poolWorldNormals;
            Vector4[] poolSrcTangents = srcMesh.tangents;
            Matrix4x4 poolL2w = poolSmr.transform.localToWorldMatrix;
            try
            {
                poolSmr.BakeMesh(bakedPool, true);
                Vector3[] pv = bakedPool.vertices;
                Vector3[] pn = bakedPool.normals;
                poolWorldVerts = new Vector3[vCount];
                poolWorldNormals = new Vector3[vCount];
                for (int i = 0; i < vCount; i++)
                {
                    poolWorldVerts[i] = poolL2w.MultiplyPoint3x4(pv[i]);
                    poolWorldNormals[i] = (pn != null && pn.Length == vCount)
                        ? poolL2w.MultiplyVector(pn[i]).normalized
                        : Vector3.forward;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bakedPool);
            }

            // Conform vertices gently to breast skin surface (+1.5mm..+10mm) & transfer exact 4-bone weights
            var newBones = new List<Transform>(16);
            var boneRemap = new Dictionary<int, int>(16);
            int MapBone(int bodyBoneIdx, float w)
            {
                if (w <= 0f || bodyBoneIdx < 0 || bodyBoneIdx >= bodyBones.Length || bodyBones[bodyBoneIdx] == null)
                    return 0;
                if (!boneRemap.TryGetValue(bodyBoneIdx, out int mapped))
                {
                    mapped = newBones.Count;
                    newBones.Add(bodyBones[bodyBoneIdx]);
                    boneRemap[bodyBoneIdx] = mapped;
                }
                return mapped;
            }

            Matrix4x4 worldToChar = charRoot.worldToLocalMatrix;
            Vector3[] dstVerts = new Vector3[vCount];
            Vector3[] conformedWorldVerts = new Vector3[vCount];
            Vector3[] dstNormals = new Vector3[vCount];
            BoneWeight[] dstWeights = new BoneWeight[vCount];

            minClearanceM = float.MaxValue;
            maxClearanceM = float.MinValue;
            const float MinProudMeters = 0.0015f;
            const float MaxProudMeters = 0.0070f;

            // Two-pass relative thickness conform: preserves sculpted droplet volume while hugging every variant's breast skin!
            int[] nearestIdx = new int[vCount];
            float[] rawSignedH = new float[vCount];
            float minRawH = float.MaxValue;
            float maxRawH = float.MinValue;
            for (int i = 0; i < vCount; i++)
            {
                Vector3 pw = poolWorldVerts[i];
                int best = FindNearestVertexIndex(pw, bodyWorldVerts, bodyRegionIndices);
                nearestIdx[i] = best;
                Vector3 bPos = bodyWorldVerts[best];
                Vector3 bNrm = bodyWorldNormals[best];
                if (bNrm.sqrMagnitude < 1e-6f) bNrm = Vector3.forward;
                float sh = Vector3.Dot(pw - bPos, bNrm);
                rawSignedH[i] = sh;
                if (sh < minRawH) minRawH = sh;
                if (sh > maxRawH) maxRawH = sh;
            }
            float rawSpan = Mathf.Max(0.004f, maxRawH - minRawH);

            for (int i = 0; i < vCount; i++)
            {
                Vector3 pw = poolWorldVerts[i];
                int best = nearestIdx[i];
                Vector3 bPos = bodyWorldVerts[best];
                Vector3 bNrm = bodyWorldNormals[best];
                if (bNrm.sqrMagnitude < 1e-6f) bNrm = Vector3.forward;

                float signedH = rawSignedH[i];
                Vector3 tangentDelta = (pw - bPos) - bNrm * signedH;
                float rel01 = Mathf.Clamp01((signedH - minRawH) / rawSpan);
                float targetH = Mathf.Lerp(MinProudMeters, MaxProudMeters, rel01);
                Vector3 conformedW = bPos + tangentDelta * 0.85f + bNrm * targetH;
                conformedWorldVerts[i] = conformedW;

                minClearanceM = Mathf.Min(minClearanceM, targetH);
                maxClearanceM = Mathf.Max(maxClearanceM, targetH);

                dstVerts[i] = worldToChar.MultiplyPoint3x4(conformedW);
                dstNormals[i] = worldToChar.MultiplyVector(poolWorldNormals[i]).normalized;

                BoneWeight bw = bodyBoneWeights[best];
                dstWeights[i] = new BoneWeight
                {
                    boneIndex0 = MapBone(bw.boneIndex0, bw.weight0), weight0 = bw.weight0,
                    boneIndex1 = MapBone(bw.boneIndex1, bw.weight1), weight1 = bw.weight1,
                    boneIndex2 = MapBone(bw.boneIndex2, bw.weight2), weight2 = bw.weight2,
                    boneIndex3 = MapBone(bw.boneIndex3, bw.weight3), weight3 = bw.weight3,
                };
            }

            if (newBones.Count == 0)
            {
                newBones.Add(charRoot);
                for (int i = 0; i < vCount; i++)
                    dstWeights[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            }

            Matrix4x4[] bindposes = new Matrix4x4[newBones.Count];
            usedBoneNames = new string[newBones.Count];
            for (int b = 0; b < newBones.Count; b++)
            {
                bindposes[b] = newBones[b].worldToLocalMatrix * charRoot.localToWorldMatrix;
                usedBoneNames[b] = newBones[b].name;
            }

            Mesh outMesh = new Mesh { name = meshName };
            outMesh.vertices = dstVerts;
            outMesh.normals = dstNormals;
            if (poolSrcTangents != null && poolSrcTangents.Length == vCount)
            {
                Matrix4x4 srcToChar = worldToChar * poolL2w;
                Vector4[] dstTangents = new Vector4[vCount];
                for (int i = 0; i < vCount; i++)
                {
                    Vector3 nt = srcToChar.MultiplyVector(new Vector3(poolSrcTangents[i].x, poolSrcTangents[i].y, poolSrcTangents[i].z)).normalized;
                    dstTangents[i] = new Vector4(nt.x, nt.y, nt.z, poolSrcTangents[i].w);
                }
                outMesh.tangents = dstTangents;
            }
            outMesh.uv = srcMesh.uv;
            outMesh.subMeshCount = srcMesh.subMeshCount;
            int[] ufParent = new int[vCount];
            for (int i = 0; i < vCount; i++) ufParent[i] = i;
            int UfFind(int x)
            {
                while (ufParent[x] != x)
                {
                    ufParent[x] = ufParent[ufParent[x]];
                    x = ufParent[x];
                }
                return x;
            }
            void UfUnion(int a, int b)
            {
                int ra = UfFind(a);
                int rb = UfFind(b);
                if (ra != rb) ufParent[rb] = ra;
            }

            for (int sm = 0; sm < srcMesh.subMeshCount; sm++)
            {
                int[] tris = srcMesh.GetTriangles(sm);
                outMesh.SetTriangles(tris, sm);
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    UfUnion(tris[t], tris[t + 1]);
                    UfUnion(tris[t + 1], tris[t + 2]);
                }
            }

            // Compute per-droplet-island radial spread UV2 + skin-hugging SpreadCollapse BlendShape
            var clusterSumW = new Dictionary<int, Vector3>(32);
            var clusterCount = new Dictionary<int, int>(32);
            var clusterOrder = new Dictionary<int, int>(32);
            int[] vertClusterRoot = new int[vCount];
            for (int i = 0; i < vCount; i++)
            {
                int r = UfFind(i);
                vertClusterRoot[i] = r;
                if (!clusterCount.TryGetValue(r, out int cnt))
                {
                    clusterOrder[r] = clusterCount.Count;
                    clusterSumW[r] = conformedWorldVerts[i];
                    clusterCount[r] = 1;
                }
                else
                {
                    clusterSumW[r] += conformedWorldVerts[i];
                    clusterCount[r] = cnt + 1;
                }
            }

            var clusterCoreW = new Dictionary<int, Vector3>(clusterCount.Count);
            var clusterCoreChar = new Dictionary<int, Vector3>(clusterCount.Count);
            var clusterMaxR = new Dictionary<int, float>(clusterCount.Count);
            foreach (var kv in clusterCount)
            {
                int r = kv.Key;
                Vector3 meanW = clusterSumW[r] / Mathf.Max(1, kv.Value);
                int cBodyIdx = FindNearestVertexIndex(meanW, bodyWorldVerts, bodyRegionIndices);
                Vector3 cNrm = bodyWorldNormals[cBodyIdx];
                if (cNrm.sqrMagnitude < 1e-6f) cNrm = Vector3.forward;
                Vector3 coreW = bodyWorldVerts[cBodyIdx] + cNrm * MinProudMeters;
                clusterCoreW[r] = coreW;
                clusterCoreChar[r] = worldToChar.MultiplyPoint3x4(coreW);
                clusterMaxR[r] = 0.008f;
            }
            for (int i = 0; i < vCount; i++)
            {
                int r = vertClusterRoot[i];
                float d = Vector3.Distance(conformedWorldVerts[i], clusterCoreW[r]);
                if (d > clusterMaxR[r]) clusterMaxR[r] = d;
            }

            Vector2[] uv2 = new Vector2[vCount];
            Vector3[] dvSpreadCollapse = new Vector3[vCount];
            Vector3[] zeroNormals = new Vector3[vCount];
            Vector3[] zeroTangents = new Vector3[vCount];
            for (int i = 0; i < vCount; i++)
            {
                int r = vertClusterRoot[i];
                float d = Vector3.Distance(conformedWorldVerts[i], clusterCoreW[r]);
                float rNorm = Mathf.Clamp01(d / Mathf.Max(0.008f, clusterMaxR[r]));
                float seed01 = (clusterOrder[r] * 0.371f) % 1.0f;
                uv2[i] = new Vector2(rNorm, seed01);
                dvSpreadCollapse[i] = (clusterCoreChar[r] - dstVerts[i]) * 0.90f;
            }
            outMesh.uv2 = uv2;

            // Preserve all pool BlendShapes (Seed, Less, Drip) transformed into character root space
            Matrix4x4 bsToChar = worldToChar * poolL2w;
            for (int s = 0; s < srcMesh.blendShapeCount; s++)
            {
                string bsName = srcMesh.GetBlendShapeName(s);
                int fc = srcMesh.GetBlendShapeFrameCount(s);
                for (int fr = 0; fr < fc; fr++)
                {
                    float fw = srcMesh.GetBlendShapeFrameWeight(s, fr);
                    Vector3[] sv = new Vector3[vCount];
                    Vector3[] sn = new Vector3[vCount];
                    Vector3[] st = new Vector3[vCount];
                    srcMesh.GetBlendShapeFrameVertices(s, fr, sv, sn, st);
                    for (int i = 0; i < vCount; i++)
                    {
                        sv[i] = bsToChar.MultiplyVector(sv[i]);
                        sn[i] = bsToChar.MultiplyVector(sn[i]);
                        st[i] = bsToChar.MultiplyVector(st[i]);
                    }
                    outMesh.AddBlendShapeFrame(bsName, fw, sv, sn, st);
                }
            }
            outMesh.AddBlendShapeFrame("SpreadCollapse", 100f, dvSpreadCollapse, zeroNormals, zeroTangents);

            outMesh.boneWeights = dstWeights;
            outMesh.bindposes = bindposes;
            outMesh.RecalculateBounds();

            SaveOrReplaceMeshAsset(outMesh, assetPath);
            return AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
        }

        private static GPZCumAnimationProfile.ViscousSurfacePatch BuildBreastCleavageHalfPatch(
            MilltinaNoBraBodyShape shape,
            string label,
            bool isLeft,
            Transform breastBone,
            Transform chestBone,
            Vector3 breastMidW,
            float upperCleavageY,
            float maxCleavageHalfW,
            Vector3[] bodyWorldVerts,
            Vector3[] bodyWorldNormals,
            BoneWeight[] bodyBoneWeights,
            Transform[] bodyBones)
        {
            if (breastBone == null)
                throw new InvalidOperationException("Missing breast bone for " + label);

            // Identify bone indices belonging specifically to this breast (Breast_L* or Breast_R*)
            string sideToken = isLeft ? "Breast_L" : "Breast_R";
            var sideBoneIdx = new HashSet<int>();
            for (int bi = 0; bi < bodyBones.Length; bi++)
            {
                if (bodyBones[bi] != null && bodyBones[bi].name.IndexOf(sideToken, StringComparison.OrdinalIgnoreCase) >= 0)
                    sideBoneIdx.Add(bi);
            }

            float sideSign = Mathf.Sign(breastBone.position.x - breastMidW.x);
            if (Mathf.Abs(sideSign) < 0.5f) sideSign = isLeft ? 1f : -1f;
            Vector3 sideDir = Vector3.right * sideSign;
            Vector3 inwardDir = -sideDir;

            float minYBound = breastMidW.y - 0.045f;
            float maxYBound = upperCleavageY + 0.012f;

            // Pass 1: collect ALL front/medial vertices strictly belonging to this breast inside the cleavage width band
            var candIdx = new List<int>(1024);
            Vector3 sumV = Vector3.zero;
            float minZCand = float.MaxValue;
            float maxLatCand = 0f;
            for (int i = 0; i < bodyWorldVerts.Length; i++)
            {
                Vector3 vW = bodyWorldVerts[i];
                if (vW.y < minYBound || vW.y > maxYBound || vW.z < chestBone.position.z + 0.025f)
                    continue;
                float lat = Vector3.Dot(vW - breastMidW, sideDir);
                if (lat < -0.006f || lat > maxCleavageHalfW)
                    continue;

                BoneWeight bw = bodyBoneWeights[i];
                float sideW =
                    (sideBoneIdx.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                    (sideBoneIdx.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                    (sideBoneIdx.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                    (sideBoneIdx.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                if (sideW < 0.20f)
                    continue;

                Vector3 nW = bodyWorldNormals[i];
                if (Vector3.Dot(nW, Vector3.forward) < -0.35f && Vector3.Dot(nW, inwardDir) < 0.10f)
                    continue;

                candIdx.Add(i);
                sumV += vW;
                if (vW.z < minZCand) minZCand = vW.z;
                if (lat > maxLatCand) maxLatCand = lat;
            }

            if (candIdx.Count < 16)
                throw new InvalidOperationException($"Too few strict cleavage wall vertices ({candIdx.Count}) for {label}.");

            // Pass 2: parameterize cleanly by azimuth around this breast's actual cleavage-wall curvature center (1-to-1, zero folding!)
            Vector3 meanV = sumV / candIdx.Count;
            Vector3 domeRef = breastMidW + sideDir * (maxLatCand + 0.025f);
            domeRef.y = meanV.y;
            domeRef.z = minZCand - 0.015f;

            var candPhi = new List<float>(candIdx.Count);
            var candY = new List<float>(candIdx.Count);
            for (int k = 0; k < candIdx.Count; k++)
            {
                Vector3 vW = bodyWorldVerts[candIdx[k]];
                Vector3 relB = vW - domeRef;
                float phi = Mathf.Atan2(Vector3.Dot(relB, Vector3.forward), Vector3.Dot(relB, inwardDir));
                candPhi.Add(phi);
                candY.Add(vW.y);
            }

            float minPhi = float.MaxValue, maxPhi = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            for (int k = 0; k < candIdx.Count; k++)
            {
                if (candPhi[k] < minPhi) minPhi = candPhi[k];
                if (candPhi[k] > maxPhi) maxPhi = candPhi[k];
                if (candY[k] < minY) minY = candY[k];
                if (candY[k] > maxY) maxY = candY[k];
            }
            float spanPhi = Mathf.Max(0.25f, maxPhi - minPhi);
            float spanY = Mathf.Max(0.03f, maxY - minY);

            const int gridU = 12;
            const int gridV = 12;
            int total = gridU * gridV;
            int[] pickedVerts = new int[total];
            for (int iy = 0; iy < gridV; iy++)
            {
                float tv = iy / (float)(gridV - 1);
                float targetY = Mathf.Lerp(minY, maxY, tv);
                for (int ix = 0; ix < gridU; ix++)
                {
                    float tu = ix / (float)(gridU - 1);
                    float targetPhi = Mathf.Lerp(minPhi, maxPhi, tu);

                    int bestVert = candIdx[0];
                    float bestD2 = float.MaxValue;
                    for (int k = 0; k < candIdx.Count; k++)
                    {
                        float dp = (candPhi[k] - targetPhi) / spanPhi;
                        float dy = (candY[k] - targetY) / spanY;
                        float d2 = dp * dp + dy * dy;
                        if (d2 < bestD2)
                        {
                            bestD2 = d2;
                            bestVert = candIdx[k];
                        }
                    }
                    pickedVerts[iy * gridU + ix] = bestVert;
                }
            }

            float impactV = Mathf.Clamp(Mathf.InverseLerp(minY, maxY, Mathf.Lerp(minY, maxY, 0.72f)), 0.55f, 0.85f);
            return PackExact4BoneSurfacePatch(
                shape, label, gridU, gridV, pickedVerts,
                bodyWorldVerts, bodyWorldNormals, bodyBoneWeights, bodyBones,
                breastBone, new Vector2(0.38f, impactV), new Vector2(0.34f, 0.28f),
                Vector3.forward);
        }

        private static GPZCumAnimationProfile.ViscousSurfacePatch BuildPlugSurfacePatch()
        {
            GameObject plugPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CumPlugPrefabPath);
            if (plugPrefab == null)
                throw new FileNotFoundException("GST_HBC_Plug_v01.prefab not found at " + CumPlugPrefabPath);

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(plugPrefab);
            try
            {
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                inst.transform.localScale = Vector3.one;

                // Pick primary non-mosaic, non-foreskin standard shaft SMR
                SkinnedMeshRenderer plugSmr = null;
                foreach (var smr in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == null || smr.sharedMesh == null) continue;
                    string n = smr.gameObject.name;
                    if (n.IndexOf("Mosaic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Foreskin", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                    if (plugSmr == null || smr.sharedMesh.vertexCount > plugSmr.sharedMesh.vertexCount)
                        plugSmr = smr;
                }
                if (plugSmr == null || plugSmr.sharedMesh == null)
                    throw new InvalidOperationException("Standard shaft SkinnedMeshRenderer not found on " + CumPlugPrefabPath);

                Transform FindBone(string name)
                {
                    foreach (Transform t in inst.GetComponentsInChildren<Transform>(true))
                        if (t != null && string.Equals(t.name, name, StringComparison.Ordinal)) return t;
                    return null;
                }

                Transform b1 = FindBone("GST_HBC.001");
                Transform b3 = FindBone("GST_HBC.003");
                Transform b5 = FindBone("GST_HBC.005");
                Transform bL = FindBone("GST_HBC_L.002");
                Transform bR = FindBone("GST_HBC_R.002");
                Transform primaryBone = b3 ?? b5 ?? b1 ?? inst.transform;

                Vector3 p0 = b1 != null ? b1.position : Vector3.zero;
                Vector3 p5 = b5 != null ? b5.position : (p0 + Vector3.forward * 0.10f);
                Vector3 shaftDir = (p5 - p0).sqrMagnitude > 1e-6f ? (p5 - p0).normalized : Vector3.forward;
                Vector3 scrotMid = (bL != null && bR != null) ? 0.5f * (bL.position + bR.position) : (p0 + Vector3.down * 0.03f);
                Vector3 ventralDir = Vector3.ProjectOnPlane(scrotMid - p0, shaftDir);
                Vector3 dorsalDir = ventralDir.sqrMagnitude > 1e-6f ? (-ventralDir.normalized) : Vector3.up;
                Vector3 sideDir = Vector3.Cross(shaftDir, dorsalDir).normalized;

                Mesh bakedPlug = new Mesh();
                Vector3[] vertsW;
                Vector3[] nrmsW;
                BoneWeight[] weights = plugSmr.sharedMesh.boneWeights;
                Transform[] bones = plugSmr.bones;
                try
                {
                    plugSmr.BakeMesh(bakedPlug, true);
                    Matrix4x4 l2w = plugSmr.transform.localToWorldMatrix;
                    Vector3[] pv = bakedPlug.vertices;
                    Vector3[] pn = bakedPlug.normals;
                    vertsW = new Vector3[pv.Length];
                    nrmsW = new Vector3[pv.Length];
                    for (int i = 0; i < pv.Length; i++)
                    {
                        vertsW[i] = l2w.MultiplyPoint3x4(pv[i]);
                        nrmsW[i] = (pn != null && pn.Length == pv.Length) ? l2w.MultiplyVector(pn[i]).normalized : dorsalDir;
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(bakedPlug);
                }

                // Exclude base L/R bulge bones so liquid ONLY coats the upper shaft & glans head
                var bulgeBoneIdx = new HashSet<int>();
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] == null) continue;
                    string bn = bones[bi].name;
                    if (bn.IndexOf("_L", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        bn.IndexOf("_R", StringComparison.OrdinalIgnoreCase) >= 0)
                        bulgeBoneIdx.Add(bi);
                }

                float minT = float.MaxValue, maxT = float.MinValue;
                for (int i = 0; i < vertsW.Length; i++)
                {
                    float t = Vector3.Dot(vertsW[i] - p0, shaftDir);
                    if (t < minT) minT = t;
                    if (t > maxT) maxT = t;
                }
                float totalLen = Mathf.Max(0.05f, maxT - minT);
                float shaftStartT = minT + totalLen * 0.36f;
                float shaftEndT = maxT - 0.0015f;

                var candIdx = new List<int>(1024);
                var candPhi = new List<float>(1024);
                var candT = new List<float>(1024);
                for (int i = 0; i < vertsW.Length; i++)
                {
                    float t = Vector3.Dot(vertsW[i] - p0, shaftDir);
                    if (t < shaftStartT || t > shaftEndT)
                        continue;

                    BoneWeight bw = weights[i];
                    float bulgeW =
                        (bulgeBoneIdx.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                        (bulgeBoneIdx.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                        (bulgeBoneIdx.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                        (bulgeBoneIdx.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (bulgeW >= 0.05f)
                        continue;

                    Vector3 axisPt = p0 + shaftDir * t;
                    Vector3 rad = vertsW[i] - axisPt;
                    float phi = Mathf.Atan2(Vector3.Dot(rad, sideDir), Vector3.Dot(rad, dorsalDir));
                    if (Mathf.Abs(phi) > 2.25f)
                        continue;

                    candIdx.Add(i);
                    candPhi.Add(phi);
                    candT.Add(t);
                }

                if (candIdx.Count < 32)
                    throw new InvalidOperationException($"Too few GST_HBC_Plug shaft/glans vertices ({candIdx.Count}).");

                const int gridU = 12;
                const int gridV = 12;
                int total = gridU * gridV;
                int[] pickedVerts = new int[total];
                float phiSpan = 4.20f;
                float tSpan = Mathf.Max(0.02f, shaftEndT - (minT + totalLen * 0.40f));

                for (int iy = 0; iy < gridV; iy++)
                {
                    float targetT = Mathf.Lerp(minT + totalLen * 0.40f, shaftEndT, iy / (float)(gridV - 1));
                    for (int ix = 0; ix < gridU; ix++)
                    {
                        float targetPhi = Mathf.Lerp(-2.10f, 2.10f, ix / (float)(gridU - 1));
                        int bestVert = candIdx[0];
                        float bestD2 = float.MaxValue;
                        for (int k = 0; k < candIdx.Count; k++)
                        {
                            float dp = (candPhi[k] - targetPhi) / phiSpan;
                            float dt = (candT[k] - targetT) / tSpan;
                            float d2 = dp * dp + dt * dt;
                            if (d2 < bestD2)
                            {
                                bestD2 = d2;
                                bestVert = candIdx[k];
                            }
                        }
                        pickedVerts[iy * gridU + ix] = bestVert;
                    }
                }

                return PackExact4BoneSurfacePatch(
                    MilltinaNoBraBodyShape.NoBra_Big100_Cow100,
                    "LivePlugShaftGlans", gridU, gridV, pickedVerts,
                    vertsW, nrmsW, weights, bones,
                    primaryBone, new Vector2(0.50f, 0.72f), new Vector2(0.36f, 0.24f),
                    dorsalDir);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        private static GPZCumAnimationProfile.ViscousSurfacePatch BuildSurfacePatchFromRegion(
            MilltinaNoBraBodyShape shape,
            string label,
            int gridU,
            int gridV,
            Vector3 originW,
            Vector3 axisU,
            Vector3 axisV,
            Vector3 frontDir,
            float minU,
            float maxU,
            float minV,
            float maxV,
            Vector2 impactUvCenter,
            Vector2 impactUvSpread,
            Vector3[] bodyWorldVerts,
            Vector3[] bodyWorldNormals,
            BoneWeight[] bodyBoneWeights,
            Transform[] bodyBones,
            List<int> regionIndices,
            Transform primaryBone)
        {
            var frontIndices = new List<int>(regionIndices.Count);
            for (int k = 0; k < regionIndices.Count; k++)
            {
                int idx = regionIndices[k];
                if (Vector3.Dot(bodyWorldNormals[idx], frontDir) >= 0.15f)
                    frontIndices.Add(idx);
            }
            if (frontIndices.Count < 16)
                frontIndices.AddRange(regionIndices);

            float[] candU = new float[frontIndices.Count];
            float[] candV = new float[frontIndices.Count];
            for (int k = 0; k < frontIndices.Count; k++)
            {
                Vector3 rel = bodyWorldVerts[frontIndices[k]] - originW;
                candU[k] = Vector3.Dot(rel, axisU);
                candV[k] = Vector3.Dot(rel, axisV);
            }

            int total = gridU * gridV;
            int[] pickedVerts = new int[total];
            for (int iy = 0; iy < gridV; iy++)
            {
                float tv = Mathf.Lerp(minV, maxV, iy / (float)(gridV - 1));
                for (int ix = 0; ix < gridU; ix++)
                {
                    float tu = Mathf.Lerp(minU, maxU, ix / (float)(gridU - 1));
                    int best = frontIndices[0];
                    float bestD2 = float.MaxValue;
                    for (int k = 0; k < frontIndices.Count; k++)
                    {
                        float du = candU[k] - tu;
                        float dv = candV[k] - tv;
                        float d2 = du * du + dv * dv;
                        if (d2 < bestD2)
                        {
                            bestD2 = d2;
                            best = frontIndices[k];
                        }
                    }
                    pickedVerts[iy * gridU + ix] = best;
                }
            }

            return PackExact4BoneSurfacePatch(
                shape, label, gridU, gridV, pickedVerts,
                bodyWorldVerts, bodyWorldNormals, bodyBoneWeights, bodyBones,
                primaryBone, impactUvCenter, impactUvSpread, frontDir);
        }

        private static GPZCumAnimationProfile.ViscousSurfacePatch PackExact4BoneSurfacePatch(
            MilltinaNoBraBodyShape shape,
            string label,
            int gridU,
            int gridV,
            int[] pickedVerts,
            Vector3[] vertsW,
            Vector3[] nrmsW,
            BoneWeight[] weights,
            Transform[] bones,
            Transform primaryBone,
            Vector2 impactUvCenter,
            Vector2 impactUvSpread,
            Vector3 fallbackNormal)
        {
            var usedBones = new List<Transform>(12);
            var boneToLocal = new Dictionary<Transform, int>(12);
            int RegisterBone(Transform bt)
            {
                if (bt == null) bt = primaryBone;
                if (!boneToLocal.TryGetValue(bt, out int mapped))
                {
                    mapped = usedBones.Count;
                    usedBones.Add(bt);
                    boneToLocal[bt] = mapped;
                }
                return mapped;
            }
            RegisterBone(primaryBone);

            int total = gridU * gridV;
            Vector3[] gridPosW = new Vector3[total];
            Vector3[] gridNrmW = new Vector3[total];
            int[] b0Arr = new int[total];
            int[] b1Arr = new int[total];
            int[] b2Arr = new int[total];
            int[] b3Arr = new int[total];
            float[] w0Arr = new float[total];
            float[] w1Arr = new float[total];
            float[] w2Arr = new float[total];
            float[] w3Arr = new float[total];

            for (int cell = 0; cell < total; cell++)
            {
                int vi = pickedVerts[cell];
                gridPosW[cell] = vertsW[vi];
                gridNrmW[cell] = nrmsW[vi].sqrMagnitude > 1e-6f ? nrmsW[vi].normalized : fallbackNormal;

                BoneWeight bw = weights[vi];
                Transform tb0 = (bw.weight0 > 0f && bw.boneIndex0 >= 0 && bw.boneIndex0 < bones.Length) ? bones[bw.boneIndex0] : primaryBone;
                Transform tb1 = (bw.weight1 > 0f && bw.boneIndex1 >= 0 && bw.boneIndex1 < bones.Length) ? bones[bw.boneIndex1] : tb0;
                Transform tb2 = (bw.weight2 > 0f && bw.boneIndex2 >= 0 && bw.boneIndex2 < bones.Length) ? bones[bw.boneIndex2] : tb0;
                Transform tb3 = (bw.weight3 > 0f && bw.boneIndex3 >= 0 && bw.boneIndex3 < bones.Length) ? bones[bw.boneIndex3] : tb0;

                float bw0 = Mathf.Max(0f, bw.weight0);
                float bw1 = Mathf.Max(0f, bw.weight1);
                float bw2 = Mathf.Max(0f, bw.weight2);
                float bw3 = Mathf.Max(0f, bw.weight3);
                float sumW = bw0 + bw1 + bw2 + bw3;
                if (sumW < 1e-4f) { bw0 = 1f; bw1 = 0f; bw2 = 0f; bw3 = 0f; sumW = 1f; }
                float invS = 1f / sumW;

                b0Arr[cell] = RegisterBone(tb0);
                b1Arr[cell] = RegisterBone(tb1);
                b2Arr[cell] = RegisterBone(tb2);
                b3Arr[cell] = RegisterBone(tb3);
                w0Arr[cell] = bw0 * invS;
                w1Arr[cell] = bw1 * invS;
                w2Arr[cell] = bw2 * invS;
                w3Arr[cell] = bw3 * invS;
            }

            // Light same-surface normal smoothing (positions stay 100% EXACT on real mesh vertices!)
            Vector3[] smoothNrmW = new Vector3[total];
            for (int iy = 0; iy < gridV; iy++)
            {
                for (int ix = 0; ix < gridU; ix++)
                {
                    int c = iy * gridU + ix;
                    Vector3 avg = gridNrmW[c] * 3.0f;
                    if (ix > 0) avg += gridNrmW[c - 1];
                    if (ix < gridU - 1) avg += gridNrmW[c + 1];
                    if (iy > 0) avg += gridNrmW[c - gridU];
                    if (iy < gridV - 1) avg += gridNrmW[c + gridU];
                    smoothNrmW[c] = avg.sqrMagnitude > 1e-6f ? avg.normalized : fallbackNormal;
                }
            }

            Vector3[] lp0 = new Vector3[total], lp1 = new Vector3[total], lp2 = new Vector3[total], lp3 = new Vector3[total];
            Vector3[] ln0 = new Vector3[total], ln1 = new Vector3[total], ln2 = new Vector3[total], ln3 = new Vector3[total];
            for (int i = 0; i < total; i++)
            {
                Matrix4x4 m0 = usedBones[b0Arr[i]].worldToLocalMatrix;
                Matrix4x4 m1 = usedBones[b1Arr[i]].worldToLocalMatrix;
                Matrix4x4 m2 = usedBones[b2Arr[i]].worldToLocalMatrix;
                Matrix4x4 m3 = usedBones[b3Arr[i]].worldToLocalMatrix;
                lp0[i] = m0.MultiplyPoint3x4(gridPosW[i]);
                lp1[i] = m1.MultiplyPoint3x4(gridPosW[i]);
                lp2[i] = m2.MultiplyPoint3x4(gridPosW[i]);
                lp3[i] = m3.MultiplyPoint3x4(gridPosW[i]);
                ln0[i] = m0.MultiplyVector(smoothNrmW[i]).normalized;
                ln1[i] = m1.MultiplyVector(smoothNrmW[i]).normalized;
                ln2[i] = m2.MultiplyVector(smoothNrmW[i]).normalized;
                ln3[i] = m3.MultiplyVector(smoothNrmW[i]).normalized;
            }

            string[] boneNames = new string[usedBones.Count];
            for (int b = 0; b < usedBones.Count; b++)
                boneNames[b] = usedBones[b].name;

            int midCell = Mathf.Clamp(Mathf.RoundToInt(impactUvCenter.y * (gridV - 1)), 0, gridV - 1) * gridU
                + Mathf.Clamp(Mathf.RoundToInt(impactUvCenter.x * (gridU - 1)), 0, gridU - 1);
            Debug.Log($"CUM_EFFECT_PATCH: Label={label} grid={gridU}x{gridV} bones=[{string.Join(",", boneNames)}] primary={primaryBone?.name} impactPosW={gridPosW[midCell]} impactNrmW={smoothNrmW[midCell]}");

            return new GPZCumAnimationProfile.ViscousSurfacePatch
            {
                bodyShape = shape,
                gridU = gridU,
                gridV = gridV,
                primaryBoneName = primaryBone != null ? primaryBone.name : boneNames[0],
                boneNames = boneNames,
                bone0 = b0Arr, bone1 = b1Arr, bone2 = b2Arr, bone3 = b3Arr,
                weight0 = w0Arr, weight1 = w1Arr, weight2 = w2Arr, weight3 = w3Arr,
                localPos0 = lp0, localPos1 = lp1, localPos2 = lp2, localPos3 = lp3,
                localNrm0 = ln0, localNrm1 = ln1, localNrm2 = ln2, localNrm3 = ln3,
                impactUvCenter = impactUvCenter,
                impactUvSpread = impactUvSpread,
            };
        }

        private static GPZCumAnimationProfile BuildOrUpdateCumAnimProfile(
            Material milkMat,
            Material particleMat,
            Material trailMat,
            Mesh jetMesh,
            Mesh dropletMesh,
            Mesh jetSlugMesh,
            Mesh strandMesh,
            GPZCumAnimationProfile.VariantCleavagePatchPair[] variantCleavagePatches,
            GPZCumAnimationProfile.ViscousSurfacePatch plugSurfacePatch,
            GPZCumAnimationProfile.ViscousSurfacePatch partnerSurfacePatch,
            GPZCumAnimationProfile.VariantPoolSet[] variantPools,
            GPZCumAnimationProfile.VariantPoolSet partnerSubNavelPool)
        {
            AnimationClip execClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(CumExecClipPath);
            AnimationClip stayClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(CumStayClipPath);
            AnimationClip clearClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(CumClearClipPath);
            if (execClip == null || stayClip == null || clearClip == null)
                throw new FileNotFoundException("Missing GPZ_Cum_Exec/Stay/Clear.anim under " + CumRootFolder + "/Clips/");

            GPZCumAnimationProfile prof = AssetDatabase.LoadAssetAtPath<GPZCumAnimationProfile>(CumAnimProfilePath);
            if (prof == null)
            {
                prof = ScriptableObject.CreateInstance<GPZCumAnimationProfile>();
                AssetDatabase.CreateAsset(prof, CumAnimProfilePath);
            }

            prof.milkMaterial = milkMat;
            prof.particleLiquidMaterial = particleMat;
            prof.particleTrailMaterial = trailMat;
            prof.jetMesh = jetMesh;
            prof.viscousDropletMesh = dropletMesh;
            prof.viscousJetSlugMesh = jetSlugMesh;
            prof.viscousStrandMesh = strandMesh;
            prof.jetScale = 1.0f;
            prof.jetNozzleLocalOffset = Vector3.zero;
            prof.variantCleavagePatches = variantCleavagePatches;
            prof.plugSurfacePatch = plugSurfacePatch;
            prof.partnerSubNavelSurfacePatch = partnerSurfacePatch;
            prof.variantPools = variantPools;
            prof.partnerSubNavelPool = partnerSubNavelPool;
            prof.execPhase = ExtractPhaseCurves(execClip);
            prof.stayPhase = ExtractPhaseCurves(stayClip);
            prof.clearPhase = ExtractPhaseCurves(clearClip);

            EditorUtility.SetDirty(prof);
            AssetDatabase.SaveAssets();
            Debug.Log($"CUM_EFFECT_PROFILE: Saved {CumAnimProfilePath} Exec={prof.execPhase.durationSec:F2}s Stay={prof.stayPhase.durationSec:F2}s Clear={prof.clearPhase.durationSec:F2}s CleavagePairs={prof.variantCleavagePatches.Length} PlugPatch={prof.HasPlugSurfacePatch} PartnerPatch={prof.HasPartnerSurfacePatch} ViscousAssets={prof.HasViscousParticleAssets}");
            return prof;
        }

        private static GPZCumAnimationProfile.PhaseCurveSet ExtractPhaseCurves(AnimationClip clip)
        {
            var phase = new GPZCumAnimationProfile.PhaseCurveSet
            {
                durationSec = Mathf.Max(0.05f, clip.length),
                jet = new GPZCumAnimationProfile.MeshChannelCurves(),
                poolA = new GPZCumAnimationProfile.MeshChannelCurves(),
                poolB = new GPZCumAnimationProfile.MeshChannelCurves(),
            };

            var bindings = AnimationUtility.GetCurveBindings(clip);
            foreach (var b in bindings)
            {
                AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
                if (curve == null) continue;
                AnimationCurve clone = new AnimationCurve(curve.keys);

                GPZCumAnimationProfile.MeshChannelCurves ch = null;
                bool isJet = false;
                if (b.path.EndsWith("GPZ_Jet", StringComparison.Ordinal)) { ch = phase.jet; isJet = true; }
                else if (b.path.EndsWith("GPZ_Pool_A", StringComparison.Ordinal)) ch = phase.poolA;
                else if (b.path.EndsWith("GPZ_Pool_B", StringComparison.Ordinal)) ch = phase.poolB;
                if (ch == null) continue;

                switch (b.propertyName)
                {
                    case "m_Enabled": ch.enabled = clone; break;
                    case "blendShape.Retract": if (isJet) ch.shape0 = clone; break;
                    case "blendShape.Droop": if (isJet) ch.shape1 = clone; break;
                    case "blendShape.TipCut": if (isJet) ch.shape2 = clone; break;
                    case "blendShape.Seed": if (!isJet) ch.shape0 = clone; break;
                    case "blendShape.Less": if (!isJet) ch.shape1 = clone; break;
                    case "blendShape.Drip": if (!isJet) ch.shape2 = clone; break;
                    case "material._Color.r": ch.colorR = clone; break;
                    case "material._Color.g": ch.colorG = clone; break;
                    case "material._Color.b": ch.colorB = clone; break;
                    case "material._Color.a": ch.colorA = clone; break;
                }
            }

            return phase;
        }

        private static void VerifyCumEffectInOpenScene(
            PlayableCumEffectController cumCtrl,
            PlayableVoiceAndCountdownController voiceCtrl,
            SettingsMenuController menuCtrl,
            CharacterAppearanceController appCtrl,
            GPZCumAnimationProfile profile)
        {
            const float dt = 1f / 60f;

            // Test 1: Asset & Material completeness gate (VRGame/URP/CumMilk + VRGame/URP/CumLiquidParticle + Droplet/Strand meshes + 3-variant & Partner surface patches)
            bool hasMatCap = profile != null && profile.milkMaterial != null && profile.milkMaterial.GetTexture("_MatCapTex") != null
                && profile.particleLiquidMaterial != null && profile.particleLiquidMaterial.GetTexture("_MatCapTex") != null
                && profile.particleTrailMaterial != null && profile.particleTrailMaterial.GetTexture("_MatCapTex") != null;
            bool shaderOk = profile != null
                && profile.milkMaterial != null && profile.milkMaterial.shader != null && string.Equals(profile.milkMaterial.shader.name, "VRGame/URP/CumMilk", StringComparison.Ordinal)
                && profile.particleLiquidMaterial != null && profile.particleLiquidMaterial.shader != null && string.Equals(profile.particleLiquidMaterial.shader.name, "VRGame/URP/CumLiquidParticle", StringComparison.Ordinal)
                && profile.particleTrailMaterial != null && profile.particleTrailMaterial.shader != null && string.Equals(profile.particleTrailMaterial.shader.name, "VRGame/URP/CumLiquidParticle", StringComparison.Ordinal)
                && profile.particleLiquidMaterial.renderQueue == 3005
                && profile.particleTrailMaterial.renderQueue == 3005;
            bool particleAssetsOk = profile != null
                && profile.HasViscousParticleAssets
                && profile.HasPlugSurfacePatch
                && profile.HasPartnerSurfacePatch
                && profile.viscousDropletMesh != null && profile.viscousDropletMesh.vertexCount >= 50
                && profile.viscousJetSlugMesh != null && profile.viscousJetSlugMesh.vertexCount >= 50
                && profile.viscousStrandMesh != null && profile.viscousStrandMesh.vertexCount >= 50;
            bool matOk = profile != null
                && profile.IsComplete
                && shaderOk
                && hasMatCap
                && particleAssetsOk;
            bool durOk = Mathf.Abs(cumCtrl.ExecDurationSec - 2.42f) < 0.05f
                && Mathf.Abs(cumCtrl.StayDurationSec - 20.0f) < 0.1f
                && Mathf.Abs(cumCtrl.ClearDurationSec - 0.8f) < 0.05f;
            var sbChkInit = UnityEngine.Object.FindFirstObjectByType<SoftBodyBreastController>(FindObjectsInactive.Exclude);
            SkinnedMeshRenderer millBodyInit = sbChkInit != null ? FindMilltinaBodySmr(sbChkInit.gameObject) : null;
            SkinnedMeshRenderer millFaceInit = sbChkInit != null ? FindNamedChildSmr(sbChkInit.gameObject, "Milltina_face") : null;
            bool millBodyReadable = millBodyInit == null || (millBodyInit.sharedMesh != null && millBodyInit.sharedMesh.isReadable);
            bool millFaceReadable = millFaceInit == null || (millFaceInit.sharedMesh != null && millFaceInit.sharedMesh.isReadable);
            string millBodyAsset = millBodyInit != null && millBodyInit.sharedMesh != null ? AssetDatabase.GetAssetPath(millBodyInit.sharedMesh) : "NULL";
            GameObject partnerPrefabChk = AssetDatabase.LoadAssetAtPath<GameObject>(CumPartnerPrefabPath);
            SkinnedMeshRenderer partnerSmrChk = partnerPrefabChk != null ? partnerPrefabChk.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            bool partnerReadable = partnerSmrChk == null || (partnerSmrChk.sharedMesh != null && partnerSmrChk.sharedMesh.isReadable);
            string partnerAsset = partnerSmrChk != null && partnerSmrChk.sharedMesh != null ? AssetDatabase.GetAssetPath(partnerSmrChk.sharedMesh) : "NULL";
            Texture2D breastMaskTexChk = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/GameCharacters/Milltina/Materials/Milltina_GPZ_BreastMask.png");
            bool breastMaskReadable = breastMaskTexChk == null || breastMaskTexChk.isReadable;
            bool readableOk = millBodyReadable && millFaceReadable && partnerReadable && breastMaskReadable;
            matOk = matOk && readableOk;
            Debug.Log($"CUM_EFFECT_TEST: Test1_AssetGate={(matOk && durOk ? "PASS" : "FAIL")} isComp={(profile?.IsComplete ?? false)} viscousAssets={particleAssetsOk} plugPatch={(profile?.HasPlugSurfacePatch ?? false)} partnerPatch={(profile?.HasPartnerSurfacePatch ?? false)} ctrlHas={cumCtrl.HasCompleteAssets} matCap={hasMatCap} shader={(profile?.particleLiquidMaterial?.shader?.name ?? "NULL")} readable=(body:{millBodyReadable}[{millBodyAsset}],face:{millFaceReadable},partner:{partnerReadable}[{partnerAsset}],gpzMask:{breastMaskReadable}) exec={cumCtrl.ExecDurationSec:F2}s stay={cumCtrl.StayDurationSec:F2}s clear={cumCtrl.ClearDurationSec:F2}s pairs={(profile?.variantCleavagePatches?.Length ?? 0)}");

            // Ensure Scene 2 (Lap) is active for Tests 2..6
            menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexLap);

            // Ensure GPZOpenXRContactBridge updates live plug pose once
            var gpz = UnityEngine.Object.FindFirstObjectByType<GPZOpenXRContactBridge>(FindObjectsInactive.Exclude);
            if (gpz != null) gpz.ApplyGPZContactsToRenderer();

            // Clean reset before simulation
            voiceCtrl.ResetDiagnosticsAndState(20261225);
            cumCtrl.ResetTelemetryForTest();

            // Test 2: Single-Press countdown (10s) -> fires Exec at 0.0s -> 3 cohesive 3D tubular spurts along plug axis -> Stay
            bool singleTriggered = voiceCtrl.TriggerSinglePressClimax(virtualPlayback: true);
            for (int f = 0; f < 597; f++)
            {
                voiceCtrl.StepSimulation(dt, virtualPlayback: true);
                cumCtrl.StepSimulation(dt);
            }
            bool beforeZeroHidden = cumCtrl.Phase == PlayableCumEffectController.CumPhase.None && !cumCtrl.IsVisible && cumCtrl.ActiveBlobCount == 0;

            for (int f = 0; f < 10; f++)
            {
                voiceCtrl.StepSimulation(dt, virtualPlayback: true);
                cumCtrl.StepSimulation(dt);
            }
            bool singleEnteredExec = cumCtrl.Phase == PlayableCumEffectController.CumPhase.Exec && cumCtrl.TriggerCount == 1;

            float maxJetAlphaSingle = 0f;
            float maxPoolAlphaExec = 0f;
            float jetToPlugErrMm = 0f;
            bool measuredJetAlign = false;
            int blobsMid = -1;
            int trailsMid = -1;
            int maxJetStreamVertsExec = 0;
            int maxJetNodesExec = 0;
            for (int f = 0; f < 150; f++)
            {
                voiceCtrl.StepSimulation(dt, virtualPlayback: true);
                cumCtrl.StepSimulation(dt);
                maxJetStreamVertsExec = Mathf.Max(maxJetStreamVertsExec, cumCtrl.ActiveJetStreamVertexCount);
                maxJetNodesExec = Mathf.Max(maxJetNodesExec, cumCtrl.ActiveJetNodeCount);
                if (cumCtrl.PoolPhase == PlayableCumEffectController.CumPhase.Exec)
                {
                    maxJetAlphaSingle = Mathf.Max(maxJetAlphaSingle, cumCtrl.LastJetAlpha);
                    maxPoolAlphaExec = Mathf.Max(maxPoolAlphaExec, cumCtrl.LastPoolAlpha);
                    if (blobsMid < 0 && cumCtrl.PoolTimeSec >= 0.55f)
                    {
                        blobsMid = cumCtrl.ActiveBlobCount;
                        trailsMid = cumCtrl.ActiveDripTrailCount;
                    }
                    if (!measuredJetAlign && cumCtrl.JetVisible && gpz != null && gpz.HasLivePlugPose)
                    {
                        jetToPlugErrMm = Vector3.Distance(cumCtrl.LastJetWorldPos, gpz.LastPlugTipWorld) * 1000f;
                        measuredJetAlign = true;
                    }
                }
            }
            float test2AxisDot = cumCtrl.LastWaveMeanAxisAlignmentDot;
            float test2SurfErrMm = cumCtrl.ComputeMaxAttachedBlobSurfaceErrorMeters() * 1000f;
            bool waveProgOk = maxJetStreamVertsExec >= 100
                && maxJetNodesExec >= 8
                && test2AxisDot >= 0.96f
                && cumCtrl.JetLandedCount >= 40
                && cumCtrl.ActiveJetStreamVertexCount == 0
                && cumCtrl.ActiveJetSlugCount == 0
                && blobsMid >= 15 && blobsMid < cumCtrl.ActiveBlobCount
                && cumCtrl.ActiveBlobCount >= 55
                && cumCtrl.ActiveMilltinaBlobCount >= 50
                && trailsMid >= 2 && cumCtrl.ActiveDripTrailCount >= 6
                && test2SurfErrMm <= 2.0f;
            bool test2Pass = singleTriggered && beforeZeroHidden && singleEnteredExec
                && maxJetAlphaSingle > 0.5f && maxPoolAlphaExec > 0.5f
                && waveProgOk
                && cumCtrl.Phase == PlayableCumEffectController.CumPhase.Stay
                && !cumCtrl.JetVisible && cumCtrl.PoolVisible
                && (!measuredJetAlign || jetToPlugErrMm <= 15f);
            Debug.Log($"CUM_EFFECT_TEST: Test2_CohesivePlugAxisStream={(test2Pass ? "PASS" : "FAIL")} before0Hidden={beforeZeroHidden} maxStreamVerts={maxJetStreamVertsExec} maxNodes={maxJetNodesExec} axisDot={test2AxisDot:F4} landed={cumCtrl.JetLandedCount} postVerts={cumCtrl.ActiveJetStreamVertexCount} blobsMid={blobsMid}->end={cumCtrl.ActiveBlobCount}(body={cumCtrl.ActiveMilltinaBodyBlobCount},face={cumCtrl.ActiveMilltinaFaceBlobCount},plg={cumCtrl.ActivePlugBlobCount}) trailsMid={trailsMid}->end={cumCtrl.ActiveDripTrailCount} surfErr={test2SurfErrMm:F2}mm jetPlugErr={jetToPlugErrMm:F1}mm postPhase={cumCtrl.Phase}");

            // Test 3: Stay holds INDEFINITELY (+25s past full 20s Stay) AND viscous drip heads walk exact curved mesh leaving bone-locked Trails!
            for (int f = 0; f < 1500; f++)
            {
                voiceCtrl.StepSimulation(dt, virtualPlayback: true);
                cumCtrl.StepSimulation(dt);
            }
            int stayTrailVerts = BakeAllTrailsVertexCount(cumCtrl);
            float staySurfErrMm = cumCtrl.ComputeMaxAttachedBlobSurfaceErrorMeters() * 1000f;
            bool test3Pass = cumCtrl.Phase == PlayableCumEffectController.CumPhase.Stay
                && !cumCtrl.JetVisible && cumCtrl.PoolVisible
                && cumCtrl.LastPoolAlpha > 0.5f
                && cumCtrl.ActiveBlobCount >= 55
                && cumCtrl.ActiveDripTrailCount >= 6
                && cumCtrl.MeanDripTravelMeters >= 0.010f
                && stayTrailVerts >= 40
                && staySurfErrMm <= 2.0f;
            Debug.Log($"CUM_EFFECT_TEST: Test3_StayIndefiniteAndCurvedDrip={(test3Pass ? "PASS" : "FAIL")} phase={cumCtrl.Phase} t={cumCtrl.PhaseTimeSec:F1}s blobs={cumCtrl.ActiveBlobCount} trails={cumCtrl.ActiveDripTrailCount}(verts={stayTrailVerts}) meanDrip={cumCtrl.MeanDripTravelMeters * 100f:F2}cm surfErr={staySurfErrMm:F2}mm poolA={cumCtrl.LastPoolAlpha:F2}");

            // Test 4: Right Stick Click Clear (0.8s smooth fade -> None, all renderers cleared!)
            bool clearStarted = cumCtrl.TriggerClear();
            float alphaAtStartClear = cumCtrl.LastPoolAlpha;
            for (int f = 0; f < 24; f++) cumCtrl.StepSimulation(dt);
            float alphaAtMidClear = cumCtrl.LastPoolAlpha;
            bool midClearOk = cumCtrl.Phase == PlayableCumEffectController.CumPhase.Clear
                && alphaAtMidClear < alphaAtStartClear && alphaAtMidClear > 0.05f;
            for (int f = 0; f < 30; f++) cumCtrl.StepSimulation(dt);
            bool endClearOk = cumCtrl.Phase == PlayableCumEffectController.CumPhase.None
                && !cumCtrl.IsVisible && !cumCtrl.JetVisible && !cumCtrl.PoolVisible
                && cumCtrl.ActiveBlobCount == 0 && cumCtrl.ActiveDripTrailCount == 0 && cumCtrl.ActiveJetStreamVertexCount == 0;
            bool test4Pass = clearStarted && midClearOk && endClearOk;
            Debug.Log($"CUM_EFFECT_TEST: Test4_RightStickClear={(test4Pass ? "PASS" : "FAIL")} startA={alphaAtStartClear:F2} midA={alphaAtMidClear:F2} endPhase={cumCtrl.Phase} blobs={cumCtrl.ActiveBlobCount} trails={cumCtrl.ActiveDripTrailCount} vis={cumCtrl.IsVisible}");

            // Test 5: Double-Press immediate Exec -> Stay
            voiceCtrl.ResetDiagnosticsAndState(20261225);
            bool dblTriggered = voiceCtrl.TriggerDoublePressOutburst(virtualPlayback: true);
            cumCtrl.StepSimulation(dt);
            bool dblExecImmediate = cumCtrl.Phase == PlayableCumEffectController.CumPhase.Exec && cumCtrl.JetVisible;
            for (int f = 0; f < 155; f++)
            {
                voiceCtrl.StepSimulation(dt, virtualPlayback: true);
                cumCtrl.StepSimulation(dt);
            }
            bool dblReachedStay = cumCtrl.Phase == PlayableCumEffectController.CumPhase.Stay && !cumCtrl.JetVisible && cumCtrl.PoolVisible && cumCtrl.ActiveBlobCount >= 55;
            bool test5Pass = dblTriggered && dblExecImmediate && dblReachedStay;
            Debug.Log($"CUM_EFFECT_TEST: Test5_DoublePressExec={(test5Pass ? "PASS" : "FAIL")} immExec={dblExecImmediate} postStay={dblReachedStay} blobs={cumCtrl.ActiveBlobCount}");

            // Test 6: Re-Trigger during Stay fires fresh cohesive stream AND additively pools WITHOUT erasing existing liquid!
            int prevTrigCount = cumCtrl.TriggerCount;
            int prevBlobs = cumCtrl.ActiveBlobCount;
            int prevTrails = cumCtrl.ActiveDripTrailCount;
            cumCtrl.TriggerCum();
            bool reTrigJetStarted = cumCtrl.JetActive
                && cumCtrl.JetVisible
                && cumCtrl.PoolPhase == PlayableCumEffectController.CumPhase.Stay
                && cumCtrl.PoolVisible
                && cumCtrl.TriggerCount == prevTrigCount + 1;
            bool poolUntouchedAllFrames = cumCtrl.PoolVisible && cumCtrl.LastPoolAlpha > 0.70f;
            float minAlphaDuringRetrig = cumCtrl.LastPoolAlpha;
            int minBlobsDuringRetrig = cumCtrl.ActiveBlobCount;
            for (int f = 0; f < 155; f++)
            {
                cumCtrl.StepSimulation(dt);
                if (!cumCtrl.PoolVisible || cumCtrl.PoolPhase != PlayableCumEffectController.CumPhase.Stay)
                    poolUntouchedAllFrames = false;
                minAlphaDuringRetrig = Mathf.Min(minAlphaDuringRetrig, cumCtrl.LastPoolAlpha);
                minBlobsDuringRetrig = Mathf.Min(minBlobsDuringRetrig, cumCtrl.ActiveBlobCount);
            }
            bool test6Pass = reTrigJetStarted
                && poolUntouchedAllFrames
                && minAlphaDuringRetrig > 0.70f
                && minBlobsDuringRetrig >= prevBlobs
                && cumCtrl.ActiveBlobCount > prevBlobs
                && cumCtrl.ActiveDripTrailCount >= prevTrails
                && !cumCtrl.JetActive
                && cumCtrl.PoolPhase == PlayableCumEffectController.CumPhase.Stay
                && cumCtrl.PoolVisible;
            Debug.Log($"CUM_EFFECT_TEST: Test6_RetriggerAccumulatesLiquid={(test6Pass ? "PASS" : "FAIL")} jetStarted={reTrigJetStarted} untouched={poolUntouchedAllFrames} blobs={prevBlobs}->min{minBlobsDuringRetrig}->end{cumCtrl.ActiveBlobCount} trails={prevTrails}->{cumCtrl.ActiveDripTrailCount} minA={minAlphaDuringRetrig:F2}");

            // Test 7: Free Live Skinned-Mesh Adhesion, Outward Orientation & Zero-Floating Surface Proof!
            bool allVariantsOk = true;
            foreach (var spec in CumVariantSpecs)
            {
                var pair = profile.FindVariantCleavagePatches(spec.shape);
                if (pair == null || !pair.IsValid) allVariantsOk = false;
            }
            bool jetRenderersOk = cumCtrl.JetStreamMeshRenderer != null && cumCtrl.JetSlugsParticleRenderer != null;

            var sbChk = UnityEngine.Object.FindFirstObjectByType<SoftBodyBreastController>(FindObjectsInactive.Exclude);
            Vector3 bMidChk = (sbChk != null && sbChk.breastLeft != null && sbChk.breastRight != null)
                ? 0.5f * (sbChk.breastLeft.position + sbChk.breastRight.position)
                : Vector3.zero;
            Vector3 chestFwdChk = (sbChk != null && sbChk.chestBone != null && sbChk.chestBone.forward.sqrMagnitude > 1e-6f)
                ? sbChk.chestBone.forward.normalized
                : Vector3.forward;
            Vector3 chestRightChk = (sbChk != null && sbChk.chestBone != null && sbChk.chestBone.right.sqrMagnitude > 1e-6f)
                ? sbChk.chestBone.right.normalized
                : Vector3.right;

            int blobVertsBaked = BakeParticleMeshStats(cumCtrl.BlobsParticleRenderer, out Vector3 bakedBlobCenterW, out Vector3 bakedBlobMeanNrmW, out float maxLatFromMidM, bMidChk, chestRightChk);
            int trailVertsBaked = BakeAllTrailsVertexCount(cumCtrl);
            float poolADistCm = Vector3.Distance(bakedBlobCenterW, bMidChk) * 100f;
            float poolADyCm = (bakedBlobCenterW.y - bMidChk.y) * 100f;
            float blobOutwardDot = Vector3.Dot(bakedBlobMeanNrmW, chestFwdChk);
            float test7SurfErrMm = cumCtrl.ComputeMaxAttachedBlobSurfaceErrorMeters() * 1000f;
            bool poolAdhesionOk = sbChk == null
                || (blobVertsBaked >= 4000
                    && trailVertsBaked >= 30
                    && test7SurfErrMm <= 2.0f
                    && poolADistCm <= 32f
                    && blobOutwardDot >= 0.25f);
            bool test7Pass = allVariantsOk && jetRenderersOk && poolAdhesionOk;
            Debug.Log($"CUM_EFFECT_TEST: Test7_FreeMeshAdhesionAndOrientation={(test7Pass ? "PASS" : "FAIL")} variantsOk={allVariantsOk} jetRenderersOk={jetRenderersOk} blobVerts={blobVertsBaked} trailVerts={trailVertsBaked} surfErr={test7SurfErrMm:F2}mm dist={poolADistCm:F1}cm dy={poolADyCm:+0.0;-0.0}cm maxLat={maxLatFromMidM * 100f:F1}cm outDot={blobOutwardDot:F2} activeShape={cumCtrl.ActiveVariantShape}");

            // Unlock sequence lock from Test 5 before testing scene switches in Tests 8..10!
            voiceCtrl.ResetDiagnosticsAndState(20261225);
            menuCtrl.SetSequenceControlLocked(false);

            // Test 8: Scene Switch Auto-Clear (Stay on Scene 2 -> switch to Scene 0 immediately clears all renderers!)
            bool wasStayBeforeSwitch = cumCtrl.Phase == PlayableCumEffectController.CumPhase.Stay && cumCtrl.PoolVisible;
            menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexKneel);
            cumCtrl.StepSimulation(dt);
            bool clearedOnSwitch = cumCtrl.Phase == PlayableCumEffectController.CumPhase.None && !cumCtrl.IsVisible && !cumCtrl.PoolVisible && cumCtrl.ActiveBlobCount == 0;
            bool test8Pass = wasStayBeforeSwitch && clearedOnSwitch;
            Debug.Log($"CUM_EFFECT_TEST: Test8_SceneSwitchAutoClear={(test8Pass ? "PASS" : "FAIL")} wasStay={wasStayBeforeSwitch} cleared={clearedOnSwitch} sceneIdx={menuCtrl.ActiveSceneIndex}");

            // Test 9: Scene 1 (Nipple) suppresses BOTH Jet and all viscous liquid completely!
            menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexNipple);
            cumCtrl.StepSimulation(dt);
            cumCtrl.TriggerCum();
            for (int f = 0; f < 25; f++) cumCtrl.StepSimulation(dt);
            bool test9Pass = cumCtrl.Phase == PlayableCumEffectController.CumPhase.None && !cumCtrl.IsVisible && !cumCtrl.JetVisible && !cumCtrl.PoolVisible && cumCtrl.ActiveBlobCount == 0;
            Debug.Log($"CUM_EFFECT_TEST: Test9_Scene1NippleSuppressed={(test9Pass ? "PASS" : "FAIL")} phase={cumCtrl.Phase} jetVis={cumCtrl.JetVisible} blobs={cumCtrl.ActiveBlobCount}");

            // Test 10: Scene 3 (AllFours) shoots STRICTLY along live tilted/horizontal plug axis (NEVER forced +Y!) & attaches freely wherever it strikes Partner!
            GameObject tempPartner = null;
            GameObject tempAllFoursPlugGo = null;
            Transform origAllFoursPlugTf = gpz != null ? gpz.worldPlugTransform : null;
            bool test10Pass = false;
            float partnerBellyDistCm = 999f;
            float partnerPoolDyCm = -999f;
            float allFoursAxisDot = 0f;
            float allFoursNozzleMatchDot = 0f;
            float allFoursSurfErrMm = 999f;
            int allFoursPartnerBlobs = 0;
            try
            {
                GameObject pPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CumPartnerPrefabPath);
                if (pPrefab != null && gpz != null)
                {
                    tempPartner = (GameObject)PrefabUtility.InstantiatePrefab(pPrefab);
                    tempPartner.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    Animator pAnim = tempPartner.GetComponent<Animator>() ?? tempPartner.GetComponentInChildren<Animator>(true);
                    Transform pHips = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.Hips) : null;
                    Transform pSpine = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.Spine) : null;
                    Transform pChest = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.Chest) : null;
                    Transform pFootL = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
                    Transform pToesL = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.LeftToes) : null;

                    Vector3 natFwd = Vector3.forward;
                    if (pFootL != null && pToesL != null)
                    {
                        Vector3 ft = pToesL.position - pFootL.position;
                        ft.y = 0f;
                        if (ft.sqrMagnitude > 1e-6f) natFwd = ft.normalized;
                    }
                    float natYawDeg = Mathf.Atan2(natFwd.x, natFwd.z) * Mathf.Rad2Deg;
                    Quaternion supineRot = Quaternion.AngleAxis(180f, Vector3.up)
                        * Quaternion.AngleAxis(-90f, Vector3.right)
                        * Quaternion.AngleAxis(-natYawDeg, Vector3.up);
                    tempPartner.transform.SetPositionAndRotation(new Vector3(0.5f, 0.25f, 0.3f), supineRot);

                    Vector3 pTorsoTarget = (pSpine != null && pChest != null)
                        ? Vector3.Lerp(pSpine.position, pChest.position, 0.45f) + Vector3.up * 0.14f
                        : (pHips != null ? pHips.position + Vector3.up * 0.15f : tempPartner.transform.position + Vector3.up * 0.15f);

                    // Position live plug ~24cm away from Partner's upper belly/chest pointing nearly HORIZONTALLY (NOT straight up!)
                    Vector3 plugDirHoriz = (pTorsoTarget - (pHips != null ? pHips.position : tempPartner.transform.position));
                    plugDirHoriz.y = 0f;
                    if (plugDirHoriz.sqrMagnitude < 1e-4f) plugDirHoriz = Vector3.forward;
                    plugDirHoriz.Normalize();
                    Vector3 tiltedPlugAxis = (plugDirHoriz * 0.94f + Vector3.up * 0.34f).normalized;
                    Vector3 plugBasePos = pTorsoTarget - tiltedPlugAxis * 0.22f + Vector3.up * 0.03f;

                    tempAllFoursPlugGo = new GameObject("CumVerifyAllFoursPlug");
                    tempAllFoursPlugGo.transform.SetPositionAndRotation(plugBasePos, Quaternion.LookRotation(tiltedPlugAxis, Vector3.up));
                    gpz.worldPlugTransform = tempAllFoursPlugGo.transform;
                    gpz.ApplyGPZContactsToRenderer();

                    menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexAllFours);
                    cumCtrl.StepSimulation(dt);
                    cumCtrl.TriggerCum();
                    for (int f = 0; f < 160; f++) cumCtrl.StepSimulation(dt);

                    allFoursNozzleMatchDot = Vector3.Dot(cumCtrl.LastJetWorldForward, tiltedPlugAxis);
                    allFoursAxisDot = cumCtrl.LastWaveMeanAxisAlignmentDot;
                    allFoursPartnerBlobs = cumCtrl.ActivePartnerBlobCount;
                    allFoursSurfErrMm = cumCtrl.ComputeMaxAttachedBlobSurfaceErrorMeters() * 1000f;
                    Vector3 expectedSubNavel = (pHips != null && pSpine != null)
                        ? Vector3.Lerp(pHips.position, pSpine.position, 0.50f)
                        : tempPartner.transform.position;
                    partnerBellyDistCm = Vector3.Distance(cumCtrl.ActivePartnerLiquidCenterWorld, expectedSubNavel) * 100f;
                    partnerPoolDyCm = (cumCtrl.ActivePartnerLiquidCenterWorld.y - expectedSubNavel.y) * 100f;

                    test10Pass = cumCtrl.IsPartnerColliderActive
                        && cumCtrl.PoolPhase == PlayableCumEffectController.CumPhase.Stay
                        && cumCtrl.PoolVisible
                        && allFoursNozzleMatchDot >= 0.99f
                        && allFoursAxisDot >= 0.96f
                        && cumCtrl.LastJetWorldForward.y < 0.50f
                        && allFoursPartnerBlobs >= 25
                        && allFoursSurfErrMm <= 2.0f;
                    Debug.Log($"CUM_EFFECT_TEST: Test10_Scene3AllFoursPlugAxisAndHit={(test10Pass ? "PASS" : "FAIL")} partnerCol={cumCtrl.IsPartnerColliderActive} nozzleMatchDot={allFoursNozzleMatchDot:F4} axisDot={allFoursAxisDot:F4} jetFwd={cumCtrl.LastJetWorldForward} partnerBlobs={allFoursPartnerBlobs} surfErr={allFoursSurfErrMm:F2}mm dy={partnerPoolDyCm:+0.0;-0.0}cm dist={partnerBellyDistCm:F1}cm");
                }
            }
            finally
            {
                if (gpz != null)
                {
                    gpz.worldPlugTransform = origAllFoursPlugTf;
                    gpz.ApplyGPZContactsToRenderer();
                }
                if (tempAllFoursPlugGo != null) UnityEngine.Object.DestroyImmediate(tempAllFoursPlugGo);
                if (tempPartner != null) UnityEngine.Object.DestroyImmediate(tempPartner);
            }

            // Test 11: VR Controller Guide UI (Right Stick Click row) & Localization
            UiLocalizationManager.Reload("ja");
            string locStickKey = UiLocalizationManager.Get("controller.right.menu_closed.stick_click_key", "");
            string locStickDesc = UiLocalizationManager.Get("controller.right.menu_closed.stick_click_desc", "");
            string locPartnerHdr = UiLocalizationManager.Get("advanced.partner_display.header", "");
            string locPartnerNorm = UiLocalizationManager.Get("advanced.partner_display.normal", "");
            string locPartnerTrans = UiLocalizationManager.Get("advanced.partner_display.translucent", "");
            string locPartnerHide = UiLocalizationManager.Get("advanced.partner_display.hidden", "");
            var guideUi = UnityEngine.Object.FindFirstObjectByType<VrControllerGuideUi>(FindObjectsInactive.Include);
            bool guideRowOk = false;
            if (guideUi != null)
            {
                guideUi.RefreshVisibilityAndText(force: true, vrActiveOverride: true);
                guideRowOk = guideUi.RightContainsKey(locStickKey);
            }
            bool test11Pass = !string.IsNullOrEmpty(locStickKey) && !string.IsNullOrEmpty(locStickDesc)
                && !string.IsNullOrEmpty(locPartnerHdr) && !string.IsNullOrEmpty(locPartnerNorm)
                && !string.IsNullOrEmpty(locPartnerTrans) && !string.IsNullOrEmpty(locPartnerHide)
                && (guideUi == null || guideRowOk);
            Debug.Log($"CUM_EFFECT_TEST: Test11_GuideAndLocalization={(test11Pass ? "PASS" : "FAIL")} stick='{locStickKey}:{locStickDesc}' guideHasRow={guideRowOk} partner='{locPartnerHdr}({locPartnerNorm}/{locPartnerTrans}/{locPartnerHide})'");

            // Test 12: Direct Live Plug Ballistic Hit & 1-to-1 Tracking (Plug points straight up/slightly into cleavage -> coats BOTH Milltina AND Plug, tracks +20mm stroke within <= 4mm!)
            menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexLap);
            cumCtrl.StepSimulation(dt);
            var gpzLive = UnityEngine.Object.FindFirstObjectByType<GPZOpenXRContactBridge>(FindObjectsInactive.Exclude);
            Transform origPlugTf = gpzLive != null ? gpzLive.worldPlugTransform : null;
            GameObject tempPlugTfGo = null;
            bool test12Pass = false;
            int plugBlobCountLive = 0;
            int millBlobCountLive = 0;
            float maxPlugSurfErrMm = 999f;
            float plugTrackDyMm = 0f;
            float millDriftDyMm = 999f;
            try
            {
                if (gpzLive != null)
                {
                    tempPlugTfGo = new GameObject("CumVerifyTempPlug");
                    Vector3 plugAnchor = bMidChk != Vector3.zero
                        ? (bMidChk + chestFwdChk * 0.165f - Vector3.up * 0.095f)
                        : new Vector3(0f, 0.78f, 0.15f);
                    // Realistic Lap/SeizaSupine upward plug pitch (~7 deg toward cleavage) so fast spurts strike Milltina & slower tail naturally coats the live plug!
                    Vector3 plugDirUp = (Vector3.up * 0.992f - chestFwdChk * 0.125f).normalized;
                    tempPlugTfGo.transform.SetPositionAndRotation(plugAnchor, Quaternion.LookRotation(plugDirUp, chestFwdChk));
                    gpzLive.worldPlugTransform = tempPlugTfGo.transform;
                    gpzLive.ApplyGPZContactsToRenderer();

                    cumCtrl.TriggerCum();
                    for (int f = 0; f < 160; f++) cumCtrl.StepSimulation(dt);

                    Vector3 plugLiquidBefore = cumCtrl.ActivePlugLiquidCenterWorld;
                    Vector3 millBefore = cumCtrl.ActiveMilltinaLiquidCenterWorld;
                    // Move live plug upward by +20mm and verify plug blobs track ~+20mm while Milltina blobs stay locked!
                    for (int f = 0; f < 4; f++)
                    {
                        tempPlugTfGo.transform.position += Vector3.up * 0.005f;
                        gpzLive.ApplyGPZContactsToRenderer();
                        cumCtrl.StepSimulation(dt);
                    }

                    plugBlobCountLive = cumCtrl.ActivePlugBlobCount;
                    millBlobCountLive = cumCtrl.ActiveMilltinaBlobCount;
                    maxPlugSurfErrMm = cumCtrl.ComputeMaxPlugBlobSurfaceErrorMeters() * 1000f;
                    plugTrackDyMm = (cumCtrl.ActivePlugLiquidCenterWorld.y - plugLiquidBefore.y) * 1000f;
                    millDriftDyMm = millBlobCountLive > 0 ? Mathf.Abs(cumCtrl.ActiveMilltinaLiquidCenterWorld.y - millBefore.y) * 1000f : 0f;

                    test12Pass = cumCtrl.LastPlugSurfaceActive
                        && cumCtrl.LastWaveMeanAxisAlignmentDot >= 0.96f
                        && plugBlobCountLive >= 10
                        && millBlobCountLive >= 10
                        && maxPlugSurfErrMm <= 4.0f
                        && plugTrackDyMm >= 14.0f && plugTrackDyMm <= 26.0f
                        && millDriftDyMm <= 4.0f;
                }
            }
            finally
            {
                if (gpzLive != null)
                {
                    gpzLive.worldPlugTransform = origPlugTf;
                    gpzLive.ApplyGPZContactsToRenderer();
                }
                if (tempPlugTfGo != null) UnityEngine.Object.DestroyImmediate(tempPlugTfGo);
            }
            Debug.Log($"CUM_EFFECT_TEST: Test12_DirectPlugHitAndTracking={(test12Pass ? "PASS" : "FAIL")} plugActive={cumCtrl.LastPlugSurfaceActive} axisDot={cumCtrl.LastWaveMeanAxisAlignmentDot:F4} plugBlobs={plugBlobCountLive} millBlobs={millBlobCountLive} maxSurfErr={maxPlugSurfErrMm:F2}mm plugTrackDy={plugTrackDyMm:+0.0;-0.0}mm millDrift={millDriftDyMm:F2}mm");

            // Test 13: Scene 0 Kneel Motion 0 & Motion 1 Top-Visible Cleavage-Root Spread + ZERO back penetration!
            bool test13Pass = false;
            int m0Front = 0, m0Back = 0, m0Plug = 0, m0Partner = 0, m0Left = 0, m0Right = 0, m0TopVis = 0, m0Tot = 0;
            int m1Front = 0, m1Back = 0, m1Plug = 0, m1Partner = 0, m1Left = 0, m1Right = 0, m1TopVis = 0, m1Tot = 0;
            float m0MeanDistCm = 999f, m1MeanDistCm = 999f, m0SurfErrMm = 999f, m1SurfErrMm = 999f;
            float m0DyCm = -999f, m1DyCm = -999f, m0UpY = -1f, m1UpY = -1f;
            bool m0RootSpread = false, m1RootSpread = false;
            if (sbChk != null && gpzLive != null)
            {
                var kneelCtrl = sbChk.GetComponent<KneelUprightPartnerController>() ?? sbChk.GetComponentInChildren<KneelUprightPartnerController>(true);
                var plugVis = sbChk.GetComponent<RuntimePlugVisualController>() ?? sbChk.GetComponentInChildren<RuntimePlugVisualController>(true);
                if (kneelCtrl != null)
                {
                    var dummyOwner = ScriptableObject.CreateInstance<SelfHandBreastStateBehaviour>();
                    var origSocketMode = gpzLive.activeSocketMode;
                    string[] kClips =
                    {
                        "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_001.anim",
                        "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_002.anim",
                    };
                    try
                    {
                        menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexKneel);
                        gpzLive.activeSocketMode = CleavageSocketMode.Vertical;
                        for (int m = 0; m < kClips.Length; m++)
                        {
                            AnimationClip kClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(kClips[m]);
                            if (kClip == null) continue;
                            kneelCtrl.RegisterKneelStateEnter(dummyOwner, m, 0f);
                            cumCtrl.ResetTelemetryForTest();
                            bool sawRootSpread = false;
                            for (int f = 0; f < 170; f++)
                            {
                                float clipT = (f * dt) % Mathf.Max(0.1f, kClip.length);
                                kClip.SampleAnimation(sbChk.gameObject, clipT);
                                kneelCtrl.SyncKneelStateUpdate(dummyOwner, m, clipT / Mathf.Max(0.1f, kClip.length));
                                kneelCtrl.StepPreSoftBody(dt);
                                gpzLive.ApplyGPZContactsToRenderer();
                                if (plugVis != null) plugVis.StepPlugVisualSync();
                                if (f == 4) cumCtrl.TriggerCum();
                                cumCtrl.StepSimulation(dt);
                                if (cumCtrl.LastNozzleUsedCleavageRootSpread) sawRootSpread = true;
                            }
                            cumCtrl.CountMilltinaFrontVsBackBlobs(out int fc, out int bc, out _, out _);
                            cumCtrl.CountMilltinaLeftRightCleavageBlobs(out int lc, out int rc, out float meanDistCm);
                            cumCtrl.CountMilltinaTopVisibleCleavageBlobs(out int topVis, out int totMill, out float dyCm, out float upY);
                            float sErrMm = cumCtrl.ComputeMaxAttachedBlobSurfaceErrorMeters() * 1000f;
                            if (m == 0)
                            {
                                m0Front = fc; m0Back = bc; m0Plug = cumCtrl.ActivePlugBlobCount; m0Partner = cumCtrl.ActivePartnerBlobCount;
                                m0Left = lc; m0Right = rc; m0MeanDistCm = meanDistCm; m0SurfErrMm = sErrMm; m0RootSpread = sawRootSpread;
                                m0TopVis = topVis; m0Tot = totMill; m0DyCm = dyCm; m0UpY = upY;
                            }
                            else
                            {
                                m1Front = fc; m1Back = bc; m1Plug = cumCtrl.ActivePlugBlobCount; m1Partner = cumCtrl.ActivePartnerBlobCount;
                                m1Left = lc; m1Right = rc; m1MeanDistCm = meanDistCm; m1SurfErrMm = sErrMm; m1RootSpread = sawRootSpread;
                                m1TopVis = topVis; m1Tot = totMill; m1DyCm = dyCm; m1UpY = upY;
                            }
                        }
                        float m0TopFrac = m0Tot > 0 ? ((float)m0TopVis / m0Tot) : 0f;
                        float m1TopFrac = m1Tot > 0 ? ((float)m1TopVis / m1Tot) : 0f;
                        test13Pass = m0RootSpread && m1RootSpread
                            && m0Back == 0 && m1Back == 0
                            && m0Front >= 30 && m1Front >= 30
                            && m0Left >= 10 && m0Right >= 10 && m1Left >= 10 && m1Right >= 10
                            && m0TopFrac >= 0.70f && m1TopFrac >= 0.70f
                            && m0DyCm >= 3.0f && m1DyCm >= 3.0f
                            && m0UpY >= 0.30f && m1UpY >= 0.30f
                            && m0MeanDistCm <= 13.0f && m1MeanDistCm <= 13.0f
                            && m0SurfErrMm <= 1.0f && m1SurfErrMm <= 1.0f;
                    }
                    finally
                    {
                        kneelCtrl.ForceClearKneelStates(true);
                        if (plugVis != null) plugVis.DestroyRuntimePlug();
                        gpzLive.activeSocketMode = origSocketMode;
                        UnityEngine.Object.DestroyImmediate(dummyOwner);
                    }
                }
            }
            Debug.Log($"CUM_EFFECT_TEST: Test13_KneelM0M1CleavageRootSpread={(test13Pass ? "PASS" : "FAIL")} M0=(root:{m0RootSpread},front:{m0Front}[L:{m0Left},R:{m0Right}],topVis:{m0TopVis}/{m0Tot},dy:{m0DyCm:+0.0;-0.0}cm,upY:{m0UpY:F2},back:{m0Back},dist:{m0MeanDistCm:F1}cm,err:{m0SurfErrMm:F2}mm,plug:{m0Plug},partner:{m0Partner}) M1=(root:{m1RootSpread},front:{m1Front}[L:{m1Left},R:{m1Right}],topVis:{m1TopVis}/{m1Tot},dy:{m1DyCm:+0.0;-0.0}cm,upY:{m1UpY:F2},back:{m1Back},dist:{m1MeanDistCm:F1}cm,err:{m1SurfErrMm:F2}mm,plug:{m1Plug},partner:{m1Partner})");

            // Test 14: GPU Breast-Shader Deformation Tracking (Puddles + Historical 3D Drip Rivulets track GPZ_RealDent with 0.00mm floating!)
            bool test14Pass = false;
            float dentBlobShiftMm = 0f;
            float dentRivuletShiftMm = 0f;
            float dentBlobErrMm = 999f;
            float dentRivuletErrMm = 999f;
            float dentRivuletCrownMm = 999f;
            int dentBlobsTracked = 0;
            int dentRivVertsTracked = 0;
            bool dentMaskLoaded = false;
            bool dentDeformActive = false;
            if (sbChk != null && gpzLive != null)
            {
                bool origEnableDent = gpzLive.enableCleavageDent;
                bool origUseReal = gpzLive.useRealDentMode;
                bool origEnableTouch = gpzLive.enableTouchDent;
                bool origEnableSquish = gpzLive.enablePalmSquishBulge;
                CleavageSocketMode origDentMode = gpzLive.activeSocketMode;
                Transform origDentPlugTf = gpzLive.worldPlugTransform;
                GameObject tempDentPlugGo = null;
                try
                {
                    menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexLap);
                    cumCtrl.ResetTelemetryForTest();

                    // Phase A: Attach puddles + multi-anchor 3D drip rivulets onto Milltina's un-dented breasts
                    gpzLive.enableCleavageDent = false;
                    gpzLive.enableTouchDent = false;
                    gpzLive.enablePalmSquishBulge = false;
                    gpzLive.worldPlugTransform = null;
                    gpzLive.ApplyGPZContactsToRenderer();

                    cumCtrl.StepSimulation(dt);
                    cumCtrl.TriggerCum();
                    for (int f = 0; f < 220; f++) cumCtrl.StepSimulation(dt);

                    var beforeBlobs = new List<Vector3>(256);
                    var beforeRivVerts = new List<Vector3>(2048);
                    cumCtrl.CopyActiveMilltinaBodyBlobPositions(beforeBlobs);
                    cumCtrl.CopyActiveRivuletVertices(beforeRivVerts);
                    dentMaskLoaded = cumCtrl.BodyColliderHasGpzMask;

                    // Choose a live pressing target right through the attached breast liquid cluster!
                    Vector3 targetPressW = beforeBlobs.Count > 0 ? cumCtrl.ActiveMilltinaLiquidCenterWorld : bMidChk;
                    Vector3 pressDirW = -chestFwdChk;
                    tempDentPlugGo = new GameObject("CumVerifyGpuDentPlug");
                    tempDentPlugGo.transform.SetPositionAndRotation(
                        targetPressW - pressDirW * 0.085f,
                        Quaternion.LookRotation(pressDirW, Vector3.up));

                    // Phase B: Activate live GPU GPZ_RealDent pushing inward right into the attached puddles & historical drip trails!
                    gpzLive.enableCleavageDent = true;
                    gpzLive.useRealDentMode = true;
                    gpzLive.activeSocketMode = CleavageSocketMode.Vertical;
                    gpzLive.worldPlugTransform = tempDentPlugGo.transform;
                    gpzLive.ApplyGPZContactsToRenderer();

                    // Step dt=0 so ONLY the GPU breast shader dent moves vertices (zero gravity/flow drift!)
                    cumCtrl.StepSimulation(0f);
                    dentDeformActive = gpzLive.HasActiveBodyDeformation && cumCtrl.BodyColliderHasActiveGpzDeform;

                    var afterBlobs = new List<Vector3>(256);
                    var afterRivVerts = new List<Vector3>(2048);
                    cumCtrl.CopyActiveMilltinaBodyBlobPositions(afterBlobs);
                    cumCtrl.CopyActiveRivuletVertices(afterRivVerts);

                    dentBlobsTracked = Mathf.Min(beforeBlobs.Count, afterBlobs.Count);
                    for (int i = 0; i < dentBlobsTracked; i++)
                    {
                        float dMm = Vector3.Distance(beforeBlobs[i], afterBlobs[i]) * 1000f;
                        if (dMm > dentBlobShiftMm) dentBlobShiftMm = dMm;
                    }
                    dentRivVertsTracked = Mathf.Min(beforeRivVerts.Count, afterRivVerts.Count);
                    for (int i = 0; i < dentRivVertsTracked; i++)
                    {
                        float dMm = Vector3.Distance(beforeRivVerts[i], afterRivVerts[i]) * 1000f;
                        if (dMm > dentRivuletShiftMm) dentRivuletShiftMm = dMm;
                    }

                    dentBlobErrMm = cumCtrl.ComputeMaxAttachedBlobSurfaceErrorMeters() * 1000f;
                    dentRivuletErrMm = cumCtrl.ComputeMaxDripRivuletSurfaceErrorMeters() * 1000f;
                    dentRivuletCrownMm = cumCtrl.ComputeMaxDripRivuletMeshToSurfaceMeters() * 1000f;

                    test14Pass = dentMaskLoaded
                        && dentDeformActive
                        && beforeBlobs.Count == afterBlobs.Count
                        && beforeRivVerts.Count == afterRivVerts.Count
                        && dentBlobsTracked >= 20
                        && dentRivVertsTracked >= 40
                        && dentBlobShiftMm >= 4.0f && dentBlobShiftMm <= 45.0f
                        && dentRivuletShiftMm >= 3.0f && dentRivuletShiftMm <= 45.0f
                        && dentBlobErrMm <= 0.5f
                        && dentRivuletErrMm <= 0.5f
                        && dentRivuletCrownMm <= 4.0f;
                }
                finally
                {
                    gpzLive.enableCleavageDent = origEnableDent;
                    gpzLive.useRealDentMode = origUseReal;
                    gpzLive.enableTouchDent = origEnableTouch;
                    gpzLive.enablePalmSquishBulge = origEnableSquish;
                    gpzLive.activeSocketMode = origDentMode;
                    gpzLive.worldPlugTransform = origDentPlugTf;
                    if (tempDentPlugGo != null) UnityEngine.Object.DestroyImmediate(tempDentPlugGo);
                    gpzLive.ApplyGPZContactsToRenderer();
                }
            }
            Debug.Log($"CUM_EFFECT_TEST: Test14_GpuBreastDentTracking={(test14Pass ? "PASS" : "FAIL")} maskOk={dentMaskLoaded} deformOn={dentDeformActive} blobs={dentBlobsTracked}(shift={dentBlobShiftMm:F2}mm,err={dentBlobErrMm:F2}mm) rivVerts={dentRivVertsTracked}(shift={dentRivuletShiftMm:F2}mm,err={dentRivuletErrMm:F2}mm,crown={dentRivuletCrownMm:F2}mm)");

            // Restore initial Scene 2 (Lap) & clean reset before exit
            menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexLap);
            cumCtrl.ResetImmediate();
            voiceCtrl.ResetDiagnosticsAndState(20261225);

            bool allPass = matOk && durOk && test2Pass && test3Pass && test4Pass && test5Pass && test6Pass && test7Pass && test8Pass && test9Pass && test10Pass && test11Pass && test12Pass && test13Pass && test14Pass;
            string resultJson = string.Format(
                CultureInfo.InvariantCulture,
                "RESULT_JSON:{{\"pass\":{0},\"exec_sec\":{1:F2},\"stay_sec\":{2:F2},\"clear_sec\":{3:F2},\"test1_asset\":{4},\"test2_plug_axis_stream\":{5},\"test3_stay_curved_drip\":{6},\"test4_clear\":{7},\"test5_double\":{8},\"test6_retrigger_accum\":{9},\"test7_free_adhesion\":{10},\"test8_scene_switch_clear\":{11},\"test9_scene1_suppressed\":{12},\"test10_allfours_plug_axis\":{13},\"test11_guide_l10n\":{14},\"test12_direct_plug\":{15},\"test13_kneel_cleavage_root\":{16},\"test14_gpu_dent_tracking\":{17},\"max_stream_verts\":{18},\"lap_axis_dot\":{19},\"allfours_axis_dot\":{20},\"surf_err_mm\":{21},\"partner_blobs\":{22},\"plug_blobs\":{23},\"plug_surf_err_mm\":{24},\"kneel_m0_back\":{25},\"kneel_m1_back\":{26},\"dent_blob_shift_mm\":{27},\"dent_rivulet_shift_mm\":{28},\"dent_blob_err_mm\":{29},\"dent_rivulet_err_mm\":{30}}}",
                allPass ? "true" : "false",
                cumCtrl.ExecDurationSec,
                cumCtrl.StayDurationSec,
                cumCtrl.ClearDurationSec,
                (matOk && durOk) ? "true" : "false",
                test2Pass ? "true" : "false",
                test3Pass ? "true" : "false",
                test4Pass ? "true" : "false",
                test5Pass ? "true" : "false",
                test6Pass ? "true" : "false",
                test7Pass ? "true" : "false",
                test8Pass ? "true" : "false",
                test9Pass ? "true" : "false",
                test10Pass ? "true" : "false",
                test11Pass ? "true" : "false",
                test12Pass ? "true" : "false",
                test13Pass ? "true" : "false",
                test14Pass ? "true" : "false",
                maxJetStreamVertsExec,
                test2AxisDot.ToString("F4", CultureInfo.InvariantCulture),
                allFoursAxisDot.ToString("F4", CultureInfo.InvariantCulture),
                test7SurfErrMm.ToString("F2", CultureInfo.InvariantCulture),
                allFoursPartnerBlobs,
                plugBlobCountLive,
                maxPlugSurfErrMm.ToString("F2", CultureInfo.InvariantCulture),
                m0Back,
                m1Back,
                dentBlobShiftMm.ToString("F2", CultureInfo.InvariantCulture),
                dentRivuletShiftMm.ToString("F2", CultureInfo.InvariantCulture),
                dentBlobErrMm.ToString("F2", CultureInfo.InvariantCulture),
                dentRivuletErrMm.ToString("F2", CultureInfo.InvariantCulture));
            Debug.Log(resultJson);

            if (!allPass)
                throw new InvalidOperationException("WireAndVerifyCumEffectBatch failed one or more tests.");
        }

        /// <summary>
        /// Diagnostic: inspects exact world coordinates, resolved bone paths, GPZ_Jet &amp; GPZ_Pool bounds,
        /// and GPU pixel visibility in MilltinaPlayableScene across Lap (startup) and Kneel scenes.
        /// </summary>
        public static void DiagnoseCumLiveSceneBatch()
        {
            var scene = EditorSceneManager.OpenScene(CumPlayableScenePath, OpenSceneMode.Single);
            var voiceCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableVoiceAndCountdownController>(FindObjectsInactive.Include);
            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var cumCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableCumEffectController>(FindObjectsInactive.Include);
            if (voiceCtrl == null || menuCtrl == null || cumCtrl == null)
                throw new InvalidOperationException("Missing controllers in MilltinaPlayableScene.");

            var gpz = UnityEngine.Object.FindFirstObjectByType<GPZOpenXRContactBridge>(FindObjectsInactive.Exclude);
            var sb = UnityEngine.Object.FindFirstObjectByType<SoftBodyBreastController>(FindObjectsInactive.Exclude);
            if (gpz != null) gpz.ApplyGPZContactsToRenderer();

            Debug.Log($"CUM_DIAG_TRANSFORM: voiceCtrlPos={voiceCtrl.transform.position} scale={voiceCtrl.transform.lossyScale} cumCtrlPos={cumCtrl.transform.position} scale={cumCtrl.transform.lossyScale}");
            if (sb != null)
            {
                Vector3 bMid = (sb.breastLeft != null && sb.breastRight != null) ? 0.5f * (sb.breastLeft.position + sb.breastRight.position) : Vector3.zero;
                Debug.Log($"CUM_DIAG_MILLTINA: root={sb.transform.name} pos={sb.transform.position} scale={sb.transform.lossyScale} chest={sb.chestBone?.position} bMid={bMid} bodySmr={FindMilltinaBodySmr(sb.gameObject)?.transform.localScale}");
                // Count all transforms named "Chest" under sb.transform
                var chests = new List<string>();
                foreach (Transform t in sb.transform.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "Chest")
                        chests.Add($"{GetHierarchyPath(t, sb.transform)}(active={t.gameObject.activeInHierarchy},pos={t.position})");
                }
                Debug.Log($"CUM_DIAG_CHESTS({chests.Count}): {string.Join(" | ", chests)}");
            }
            if (gpz != null)
            {
                bool hasPlugTf = gpz.worldPlugTransform != null;
                Debug.Log($"CUM_DIAG_PLUG: hasLive={gpz.HasLivePlugPose} base={gpz.LastPlugBaseWorld} tip={gpz.LastPlugTipWorld} axis={gpz.LastPlugAxisWorld} plugObj={(hasPlugTf ? gpz.worldPlugTransform.name : "NULL")} active={(hasPlugTf && gpz.worldPlugTransform.gameObject.activeInHierarchy)} mode={gpz.activeSocketMode}");
            }

            // Also sample Lap M1 (startup playable motion) to inspect kneeling/sitting coordinates!
            AnimationClip lapM1 = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Lap_001.anim");
            if (lapM1 != null && sb != null)
            {
                lapM1.SampleAnimation(sb.gameObject, 0.2f);
                Vector3 bMidLap = (sb.breastLeft != null && sb.breastRight != null) ? 0.5f * (sb.breastLeft.position + sb.breastRight.position) : Vector3.zero;
                Debug.Log($"CUM_DIAG_LAP_POSE: chest={sb.chestBone?.position} bMid={bMidLap} chestFwd={sb.chestBone?.forward} chestUp={sb.chestBone?.up}");
            }

            // Trigger cum and step to pulse 1 peak (t = 0.33s)
            cumCtrl.ResetTelemetryForTest();
            cumCtrl.TriggerCum();
            for (int f = 0; f < 20; f++) cumCtrl.StepSimulation(1f / 60f);

            int jVerts033 = BakeParticleMeshStats(cumCtrl.JetSlugsParticleRenderer, out Vector3 jCenter033, out _);
            int jtVerts033 = cumCtrl.ActiveJetStreamVertexCount;
            int bVerts033 = BakeParticleMeshStats(cumCtrl.BlobsParticleRenderer, out Vector3 bCenter033, out Vector3 bNrm033);
            Debug.Log($"CUM_DIAG_STATE@0.33s: phase={cumCtrl.Phase} t={cumCtrl.PhaseTimeSec:F2}s jetVis={cumCtrl.JetVisible} jetNodes={cumCtrl.ActiveJetNodeCount}(slugVerts={jVerts033},streamVerts={jtVerts033},c={jCenter033}) landed={cumCtrl.JetLandedCount} blobs={cumCtrl.ActiveBlobCount}(mill={cumCtrl.ActiveMilltinaBlobCount},plg={cumCtrl.ActivePlugBlobCount},verts={bVerts033},c={bCenter033},nrm={bNrm033}) trails={cumCtrl.ActiveDripTrailCount}");

            // Step to Stay (t = 2.6s)
            for (int f = 0; f < 140; f++) cumCtrl.StepSimulation(1f / 60f);
            int bVertsStay = BakeParticleMeshStats(cumCtrl.BlobsParticleRenderer, out Vector3 bCenterStay, out Vector3 bNrmStay);
            int tVertsStay = BakeAllTrailsVertexCount(cumCtrl);
            Debug.Log($"CUM_DIAG_STATE@Stay: phase={cumCtrl.Phase} t={cumCtrl.PhaseTimeSec:F2}s jetVis={cumCtrl.JetVisible} blobs={cumCtrl.ActiveBlobCount}(verts={bVertsStay},c={bCenterStay},nrm={bNrmStay}) trails={cumCtrl.ActiveDripTrailCount}(verts={tVertsStay}) dripTravel={cumCtrl.MeanDripTravelMeters * 100f:F2}cm");

            // Step to Stay end (t = 20s)
            for (int f = 0; f < 1200; f++) cumCtrl.StepSimulation(1f / 60f);
            int tVerts20 = BakeAllTrailsVertexCount(cumCtrl);
            Debug.Log($"CUM_DIAG_STATE@Stay20s: blobs={cumCtrl.ActiveBlobCount} trails={cumCtrl.ActiveDripTrailCount}(verts={tVerts20}) dripTravel={cumCtrl.MeanDripTravelMeters * 100f:F2}cm");

            // Also log native GPZ_Milk.fbx local scales & BlendShape bounds
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(CumMilkFbxPath);
            if (fbx != null)
            {
                foreach (var smr in fbx.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    Debug.Log($"CUM_DIAG_FBX[{smr.name}]: localPos={smr.transform.localPosition} localScale={smr.transform.localScale} lossyScale={smr.transform.lossyScale} meshBounds={smr.sharedMesh?.bounds} bsCount={smr.sharedMesh?.blendShapeCount}");
                }
            }

            // Diagnose ACTUAL Scene 0 Kneel Motion 0 (PZ1_Kneel_001) & Motion 1 (PZ1_Kneel_002) with live KneelUprightPartnerController + RuntimePlugVisualController!
            if (sb != null && gpz != null)
            {
                var kneelCtrl = sb.GetComponent<KneelUprightPartnerController>() ?? sb.GetComponentInChildren<KneelUprightPartnerController>(true);
                var plugVis = sb.GetComponent<RuntimePlugVisualController>() ?? sb.GetComponentInChildren<RuntimePlugVisualController>(true);
                string[] kneelClipPaths =
                {
                    "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_001.anim",
                    "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_002.anim",
                };
                if (kneelCtrl != null)
                {
                    var dummyOwner = ScriptableObject.CreateInstance<SelfHandBreastStateBehaviour>();
                    var origSocketMode = gpz.activeSocketMode;
                    try
                    {
                        menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexKneel);
                        gpz.activeSocketMode = CleavageSocketMode.Vertical;
                        for (int m = 0; m < kneelClipPaths.Length; m++)
                        {
                            AnimationClip kClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(kneelClipPaths[m]);
                            if (kClip == null) continue;
                            kneelCtrl.RegisterKneelStateEnter(dummyOwner, m, 0f);
                            cumCtrl.ResetTelemetryForTest();
                            for (int f = 0; f < 170; f++)
                            {
                                float tSec = f * (1f / 60f);
                                float clipT = (tSec % Mathf.Max(0.1f, kClip.length));
                                kClip.SampleAnimation(sb.gameObject, clipT);
                                kneelCtrl.SyncKneelStateUpdate(dummyOwner, m, clipT / Mathf.Max(0.1f, kClip.length));
                                kneelCtrl.StepPreSoftBody(1f / 60f);
                                gpz.ApplyGPZContactsToRenderer();
                                if (plugVis != null) plugVis.StepPlugVisualSync();
                                if (f == 4) cumCtrl.TriggerCum();
                                cumCtrl.StepSimulation(1f / 60f);
                            }
                            cumCtrl.CountMilltinaFrontVsBackBlobs(out int fCnt, out int bCnt, out float minFwdM, out float minNrmDot);
                            Vector3 chPos = sb.chestBone != null ? sb.chestBone.position : Vector3.zero;
                            Vector3 chFwd = sb.chestBone != null ? sb.chestBone.forward : Vector3.forward;
                            Vector3 tipPos = plugVis != null && plugVis.IsPlugVisible ? plugVis.LastVisualTipWorld : gpz.LastPlugTipWorld;
                            Vector3 tipDir = plugVis != null && plugVis.IsPlugVisible ? plugVis.LastVisualTipDirectionWorld : gpz.LastPlugAxisWorld;
                            float tipInFrontOfChestCm = Vector3.Dot(tipPos - chPos, chFwd) * 100f;
                            Debug.Log($"CUM_DIAG_KNEEL_M{m}: plugVis={(plugVis != null && plugVis.IsPlugVisible)} tipPos={tipPos} tipDir={tipDir} tipFrontOfChest={tipInFrontOfChestCm:+0.0;-0.0}cm chFwd={chFwd} dot(tipDir,chFwd)={Vector3.Dot(tipDir, chFwd):F2} blobs={cumCtrl.ActiveBlobCount}(mill={cumCtrl.ActiveMilltinaBlobCount}:front={fCnt},back={bCnt},plug={cumCtrl.ActivePlugBlobCount},partner={cumCtrl.ActivePartnerBlobCount}) minSignedFwd={minFwdM * 100f:+0.0;-0.0}cm minNrmDot={minNrmDot:F2}");
                        }
                    }
                    finally
                    {
                        kneelCtrl.ForceClearKneelStates(true);
                        if (plugVis != null) plugVis.DestroyRuntimePlug();
                        gpz.activeSocketMode = origSocketMode;
                        UnityEngine.Object.DestroyImmediate(dummyOwner);
                        menuCtrl.SelectScene(PlayableCumEffectController.SceneIndexLap);
                    }
                }
            }

            cumCtrl.ResetImmediate();
        }

        /// <summary>
        /// GPU Render Verification (run with -Graphics): renders Milltina's chest close-up in
        /// (1) Baseline None, (2) Exec@0.33s (Jet pulse 1 peak), (3) Stay (Pool_A/B on breasts), (4) Post-Clear
        /// and asserts non-zero GPU pixel diffs for BOTH GPZ_Jet and GPZ_Pool_A/B plus exact 0 diff after Clear.
        /// </summary>
        public static void VerifyCumEffectGpuBatch()
        {
            GameObject camGo = null;
            GameObject tempPlugGo = null;
            RenderTexture rt = null;
            Texture2D texBase = null, texJet = null, texPoolMid = null, texPool = null, texPlugBase = null, texPlugWrap = null, texClear = null, texKneelTopBase = null, texKneelTopPool = null;
            try
            {
                EditorSceneManager.OpenScene(CumPlayableScenePath, OpenSceneMode.Single);
                var cumCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableCumEffectController>(FindObjectsInactive.Include);
                var menuCtrlGpu = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var sb = UnityEngine.Object.FindFirstObjectByType<SoftBodyBreastController>(FindObjectsInactive.Exclude);
                var gpzGpu = UnityEngine.Object.FindFirstObjectByType<GPZOpenXRContactBridge>(FindObjectsInactive.Exclude);
                if (cumCtrl == null || sb == null)
                    throw new InvalidOperationException("Missing PlayableCumEffectController or SoftBodyBreastController.");
                if (menuCtrlGpu != null)
                    menuCtrlGpu.SelectScene(PlayableCumEffectController.SceneIndexLap);
                if (gpzGpu != null)
                    gpzGpu.ApplyGPZContactsToRenderer();

                Vector3 chestCenter = (sb.breastLeft != null && sb.breastRight != null)
                    ? 0.5f * (sb.breastLeft.position + sb.breastRight.position)
                    : (sb.chestBone != null ? sb.chestBone.position : new Vector3(0f, 0.84f, 0f));

                camGo = new GameObject("CumGpuVerifyCam");
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.12f, 0.14f, 0.18f, 1f);
                cam.fieldOfView = 38f;
                cam.nearClipPlane = 0.02f;
                cam.farClipPlane = 10f;
                // Position camera 0.55m in front of Milltina's breasts (+Z) looking directly at cleavage
                Vector3 fwd = sb.transform.forward;
                Vector3 up = Vector3.up;
                Vector3 camPos = chestCenter + fwd * 0.55f + up * 0.04f;
                cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation((chestCenter + fwd * 0.08f + up * 0.02f) - camPos, Vector3.up));
                Debug.Log($"CUM_GPU_CAM: camPos={camPos} camFwd={cam.transform.forward} chestFwd={sb.chestBone?.forward} rootFwd={sb.transform.forward}");

                const int W = 512, H = 512;
                rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
                rt.Create();
                cam.targetTexture = rt;

                Texture2D Capture()
                {
                    cam.Render();
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    Texture2D tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    tex.Apply();
                    RenderTexture.active = prev;
                    return tex;
                }

                // Warm up URP render pipeline + shaders before capturing baseline
                cumCtrl.ResetImmediate();
                cam.Render();
                cam.Render();

                int CountDiffPixels(Texture2D a, Texture2D b, out float meanLumaDiff)
                {
                    Color32[] pa = a.GetPixels32();
                    Color32[] pb = b.GetPixels32();
                    int diffCount = 0;
                    double lumaSum = 0;
                    for (int i = 0; i < pa.Length; i++)
                    {
                        int d = Mathf.Abs(pa[i].r - pb[i].r) + Mathf.Abs(pa[i].g - pb[i].g) + Mathf.Abs(pa[i].b - pb[i].b);
                        if (d > 18)
                        {
                            diffCount++;
                            lumaSum += d / 3.0;
                        }
                    }
                    meanLumaDiff = diffCount > 0 ? (float)(lumaSum / diffCount) : 0f;
                    return diffCount;
                }

                // 1. Baseline (None)
                texBase = Capture();

                // 2. Exec @ 0.25s (Pulse 1 mid-flight -> cohesive 3D tubular liquid stream ONLY, attached blobs hidden!)
                cumCtrl.TriggerCum();
                for (int f = 0; f < 15; f++) cumCtrl.StepSimulation(1f / 60f);
                cumCtrl.SetLiquidRenderersEnabledForCapture(false);
                cumCtrl.SetJetRenderersEnabledForCapture(true);
                int gpuJetNodes = cumCtrl.ActiveJetNodeCount;
                int gpuJetStreamVerts = cumCtrl.ActiveJetStreamVertexCount;
                Vector3 jetVP = cam.WorldToViewportPoint(cumCtrl.LastJetWorldPos);
                texJet = Capture();
                cumCtrl.SetLiquidRenderersEnabledForCapture(true);

                // 3a. Exec @ 0.55s (Pulse 1 landed cohesive puddles on Milltina, flying jet hidden!)
                for (int f = 0; f < 18; f++) cumCtrl.StepSimulation(1f / 60f);
                cumCtrl.SetJetRenderersEnabledForCapture(false);
                texPoolMid = Capture();
                cumCtrl.SetJetRenderersEnabledForCapture(true);

                // 3b. Stay @ ~4.0s (All 3 spurts landed, 0 flying stream verts remaining, coalesced glossy puddles + bone-locked curved drip trails!)
                for (int f = 0; f < 210; f++) cumCtrl.StepSimulation(1f / 60f);
                int gpuPostStreamVerts = cumCtrl.ActiveJetStreamVertexCount;
                int gpuBlobVerts = BakeParticleMeshStats(cumCtrl.BlobsParticleRenderer, out Vector3 poolAC, out Vector3 gpuBlobNrm);
                int gpuTrailVerts = BakeAllTrailsVertexCount(cumCtrl);
                Vector3 poolVP = cam.WorldToViewportPoint(poolAC);
                float poolDyCm = (poolAC.y - chestCenter.y) * 100f;
                texPool = Capture();

                // 3c. Direct Live Plug Surface Attachment GPU verification: place a skin-toned test capsule matching the rounded glans aiming upward slightly into cleavage!
                Transform origPlugTf = gpzGpu != null ? gpzGpu.worldPlugTransform : null;
                tempPlugGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                tempPlugGo.name = "CumGpuTempPlug";
                Material tempPlugMat = null;
                var plugMr = tempPlugGo.GetComponent<MeshRenderer>();
                if (plugMr != null)
                {
                    Shader litSh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                    if (litSh != null)
                    {
                        tempPlugMat = new Material(litSh);
                        tempPlugMat.color = new Color(0.58f, 0.40f, 0.36f, 1f);
                        plugMr.sharedMaterial = tempPlugMat;
                    }
                }
                Vector3 gpuPlugDir = (Vector3.up * 0.992f - fwd * 0.125f).normalized;
                Vector3 gpuPlugBase = chestCenter + fwd * 0.165f - Vector3.up * 0.095f;
                tempPlugGo.transform.SetPositionAndRotation(gpuPlugBase + gpuPlugDir * 0.068f, Quaternion.FromToRotation(Vector3.up, gpuPlugDir));
                tempPlugGo.transform.localScale = new Vector3(0.036f, 0.068f, 0.036f);
                cumCtrl.ResetImmediate();
                texPlugBase = Capture();
                GameObject plugAxisGo = new GameObject("CumGpuTempPlugAxis");
                plugAxisGo.transform.SetPositionAndRotation(gpuPlugBase, Quaternion.LookRotation(gpuPlugDir, fwd));
                if (gpzGpu != null)
                {
                    gpzGpu.worldPlugTransform = plugAxisGo.transform;
                    gpzGpu.ApplyGPZContactsToRenderer();
                }
                cumCtrl.TriggerCum();
                for (int f = 0; f < 170; f++) cumCtrl.StepSimulation(1f / 60f);
                int gpuPlugBlobs = cumCtrl.ActivePlugBlobCount;
                float gpuPlugErrMm = cumCtrl.ComputeMaxPlugBlobSurfaceErrorMeters() * 1000f;
                texPlugWrap = Capture();
                if (gpzGpu != null)
                {
                    gpzGpu.worldPlugTransform = origPlugTf;
                    gpzGpu.ApplyGPZContactsToRenderer();
                }
                UnityEngine.Object.DestroyImmediate(plugAxisGo);
                UnityEngine.Object.DestroyImmediate(tempPlugGo);
                if (tempPlugMat != null) UnityEngine.Object.DestroyImmediate(tempPlugMat);
                tempPlugGo = null;

                // 4. Clear (Right Stick Click / R key -> 0.85s -> None)
                cumCtrl.TriggerClear();
                for (int f = 0; f < 55; f++) cumCtrl.StepSimulation(1f / 60f);
                texClear = Capture();

                // 5. Kneel M0 Overhead Top-Down GPU Visibility Verification ("上から見た胸の谷間"!)
                int kneelTopDiffPx = 0;
                var kneelGpu = sb.GetComponent<KneelUprightPartnerController>() ?? sb.GetComponentInChildren<KneelUprightPartnerController>(true);
                var plugVisGpu = sb.GetComponent<RuntimePlugVisualController>() ?? sb.GetComponentInChildren<RuntimePlugVisualController>(true);
                if (kneelGpu != null && gpzGpu != null && menuCtrlGpu != null)
                {
                    var dummyGpuOwner = ScriptableObject.CreateInstance<SelfHandBreastStateBehaviour>();
                    var origModeGpu = gpzGpu.activeSocketMode;
                    AnimationClip k0Clip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_001.anim");
                    try
                    {
                        if (k0Clip != null)
                        {
                            menuCtrlGpu.SelectScene(PlayableCumEffectController.SceneIndexKneel);
                            gpzGpu.activeSocketMode = CleavageSocketMode.Vertical;
                            kneelGpu.RegisterKneelStateEnter(dummyGpuOwner, 0, 0f);
                            cumCtrl.ResetImmediate();

                            // Step to static M0 frame & aim overhead standing-partner camera directly DOWN at upper cleavage!
                            for (int f = 0; f < 170; f++)
                            {
                                float clipT = (f * (1f / 60f)) % Mathf.Max(0.1f, k0Clip.length);
                                k0Clip.SampleAnimation(sb.gameObject, clipT);
                                kneelGpu.SyncKneelStateUpdate(dummyGpuOwner, 0, clipT / Mathf.Max(0.1f, k0Clip.length));
                                kneelGpu.StepPreSoftBody(1f / 60f);
                                gpzGpu.ApplyGPZContactsToRenderer();
                                if (plugVisGpu != null) plugVisGpu.StepPlugVisualSync();
                                if (f == 4) cumCtrl.TriggerCum();
                                cumCtrl.StepSimulation(1f / 60f);
                            }

                            // Hide partner mesh briefly for unobstructed top-down cleavage view (first-person VR standing POV!)
                            GameObject kPartner = kneelGpu.ActivePartnerInstance;
                            bool prevPartnerAct = kPartner != null && kPartner.activeSelf;
                            if (kPartner != null) kPartner.SetActive(false);

                            // EditMode Frozen-Skinning Guard: force all Milltina SMRs to re-upload the sampled Kneel M0 bone matrices before GPU capture!
                            var millSmrs = sb.transform.root.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                            var prevForceMat = new bool[millSmrs.Length];
                            var prevOffscreen = new bool[millSmrs.Length];
                            for (int si = 0; si < millSmrs.Length; si++)
                            {
                                prevForceMat[si] = millSmrs[si].forceMatrixRecalculationPerRender;
                                prevOffscreen[si] = millSmrs[si].updateWhenOffscreen;
                                millSmrs[si].forceMatrixRecalculationPerRender = true;
                                millSmrs[si].updateWhenOffscreen = true;
                                millSmrs[si].enabled = false;
                                millSmrs[si].enabled = true;
                            }

                            Vector3 kMid = (sb.breastLeft != null && sb.breastRight != null)
                                ? 0.5f * (sb.breastLeft.position + sb.breastRight.position)
                                : chestCenter;
                            Vector3 kFwd = sb.chestBone != null ? sb.chestBone.forward.normalized : fwd;
                            // Position camera at close overhead standing-partner POV looking ~52deg DOWN directly into upper cleavage!
                            Vector3 topTarget = cumCtrl.ActiveMilltinaBlobCount > 0
                                ? cumCtrl.ActiveMilltinaLiquidCenterWorld
                                : (kMid + kFwd * 0.085f + Vector3.up * 0.050f);
                            Vector3 topCamPos = topTarget + Vector3.up * 0.26f + kFwd * 0.20f;
                            cam.transform.SetPositionAndRotation(topCamPos, Quaternion.LookRotation(topTarget - topCamPos, Vector3.up));
                            Vector3 kLiqVp = cam.WorldToViewportPoint(topTarget);

                            // Warm up 1 render so URP + SMR GPU skinning buffers settle cleanly on the Kneel M0 pose
                            cam.Render();
                            texKneelTopPool = Capture();
                            cumCtrl.SetLiquidRenderersEnabledForCapture(false);
                            texKneelTopBase = Capture();
                            cumCtrl.SetLiquidRenderersEnabledForCapture(true);
                            kneelTopDiffPx = CountDiffPixels(texKneelTopBase, texKneelTopPool, out float kneelTopLuma);
                            Debug.Log($"CUM_GPU_KNEEL_TOP: diffPx={kneelTopDiffPx}(luma={kneelTopLuma:F1}) blobs={cumCtrl.ActiveBlobCount}(mill={cumCtrl.ActiveMilltinaBlobCount},plug={cumCtrl.ActivePlugBlobCount},rivVerts={cumCtrl.ActiveDripRivuletVertexCount}) root={cumCtrl.LastNozzleUsedCleavageRootSpread} topTarget={topTarget} vp={kLiqVp}");

                            for (int si = 0; si < millSmrs.Length; si++)
                            {
                                millSmrs[si].forceMatrixRecalculationPerRender = prevForceMat[si];
                                millSmrs[si].updateWhenOffscreen = prevOffscreen[si];
                            }
                            if (kPartner != null) kPartner.SetActive(prevPartnerAct);
                        }
                    }
                    finally
                    {
                        kneelGpu.ForceClearKneelStates(true);
                        if (plugVisGpu != null) plugVisGpu.DestroyRuntimePlug();
                        gpzGpu.activeSocketMode = origModeGpu;
                        UnityEngine.Object.DestroyImmediate(dummyGpuOwner);
                        menuCtrlGpu.SelectScene(PlayableCumEffectController.SceneIndexLap);
                        cumCtrl.ResetImmediate();
                    }
                }

                int jetDiffPx = CountDiffPixels(texBase, texJet, out float jetLuma);
                int poolMidDiffPx = CountDiffPixels(texBase, texPoolMid, out _);
                int poolDiffPx = CountDiffPixels(texBase, texPool, out float poolLuma);
                int plugWrapDiffPx = CountDiffPixels(texPlugBase, texPlugWrap, out _);
                int clearDiffPx = CountDiffPixels(texBase, texClear, out _);
                int poolVsClear = CountDiffPixels(texClear, texPool, out _);

                bool pass = jetDiffPx >= 80
                    && gpuJetNodes >= 8
                    && gpuJetStreamVerts >= 100
                    && gpuPostStreamVerts == 0
                    && poolMidDiffPx >= 25
                    && poolDiffPx > poolMidDiffPx
                    && poolDiffPx >= 150
                    && plugWrapDiffPx >= 120
                    && gpuPlugBlobs >= 10
                    && gpuPlugErrMm <= 4.0f
                    && gpuTrailVerts >= 30
                    && kneelTopDiffPx >= 400
                    && clearDiffPx <= 10;
                Debug.Log($"CUM_GPU_VERIFY: {(pass ? "PASS" : "FAIL")} jetDiffPx={jetDiffPx}(nodes={gpuJetNodes},streamVerts={gpuJetStreamVerts},postVerts={gpuPostStreamVerts},luma={jetLuma:F1},vp={jetVP}) poolMidPx={poolMidDiffPx} poolFullPx={poolDiffPx}(vsClr={poolVsClear},luma={poolLuma:F1},vp={poolVP}) plugCoatPx={plugWrapDiffPx}(plugBlobs={gpuPlugBlobs},err={gpuPlugErrMm:F2}mm) kneelTopDiffPx={kneelTopDiffPx} clearDiffPx={clearDiffPx} blobVerts={gpuBlobVerts} trailVerts={gpuTrailVerts} nrm={gpuBlobNrm} poolCenter={poolAC} chestCenter={chestCenter} poolDy={poolDyCm:+0.0;-0.0}cm");
                Debug.Log(string.Format(
                    CultureInfo.InvariantCulture,
                    "RESULT_JSON:{{\"pass\":{0},\"jet_diff_px\":{1},\"jet_nodes\":{2},\"jet_stream_verts\":{3},\"pool_mid_diff_px\":{4},\"pool_diff_px\":{5},\"plug_coat_diff_px\":{6},\"kneel_top_diff_px\":{7},\"clear_diff_px\":{8},\"pool_dy_cm\":{9},\"plug_blobs\":{10},\"plug_err_mm\":{11},\"trail_verts\":{12}}}",
                    pass ? "true" : "false", jetDiffPx, gpuJetNodes, gpuJetStreamVerts, poolMidDiffPx, poolDiffPx, plugWrapDiffPx, kneelTopDiffPx, clearDiffPx, poolDyCm.ToString("F2", CultureInfo.InvariantCulture), gpuPlugBlobs, gpuPlugErrMm.ToString("F2", CultureInfo.InvariantCulture), gpuTrailVerts));

                if (!pass)
                    throw new InvalidOperationException("VerifyCumEffectGpuBatch failed visual render assertions.");
            }
            finally
            {
                if (tempPlugGo != null) UnityEngine.Object.DestroyImmediate(tempPlugGo);
                if (texBase != null) UnityEngine.Object.DestroyImmediate(texBase);
                if (texJet != null) UnityEngine.Object.DestroyImmediate(texJet);
                if (texPoolMid != null) UnityEngine.Object.DestroyImmediate(texPoolMid);
                if (texPool != null) UnityEngine.Object.DestroyImmediate(texPool);
                if (texPlugBase != null) UnityEngine.Object.DestroyImmediate(texPlugBase);
                if (texPlugWrap != null) UnityEngine.Object.DestroyImmediate(texPlugWrap);
                if (texClear != null) UnityEngine.Object.DestroyImmediate(texClear);
                if (texKneelTopBase != null) UnityEngine.Object.DestroyImmediate(texKneelTopBase);
                if (texKneelTopPool != null) UnityEngine.Object.DestroyImmediate(texKneelTopPool);
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static string GetHierarchyPath(Transform t, Transform stopAt)
        {
            if (t == null) return "NULL";
            var stack = new List<string>();
            Transform cur = t;
            while (cur != null && cur != stopAt)
            {
                stack.Add(cur.name);
                cur = cur.parent;
            }
            stack.Reverse();
            return string.Join("/", stack);
        }

        private static void LogBakedWorldBounds(string label, SkinnedMeshRenderer smr)
        {
            if (smr == null || smr.sharedMesh == null)
            {
                Debug.Log($"CUM_DIAG_BOUNDS[{label}]: NULL");
                return;
            }
            Mesh m = new Mesh();
            try
            {
                smr.BakeMesh(m, true);
                Vector3[] vs = m.vertices;
                if (vs == null || vs.Length == 0)
                {
                    Debug.Log($"CUM_DIAG_BOUNDS[{label}]: EMPTY");
                    return;
                }
                Matrix4x4 l2w = smr.transform.localToWorldMatrix;
                Bounds b = new Bounds(l2w.MultiplyPoint3x4(vs[0]), Vector3.zero);
                for (int i = 1; i < vs.Length; i++)
                    b.Encapsulate(l2w.MultiplyPoint3x4(vs[i]));
                Debug.Log($"CUM_DIAG_BOUNDS[{label}]: enabled={smr.enabled} smrPos={smr.transform.position} smrScale={smr.transform.lossyScale} center={b.center} size={b.size} min={b.min} max={b.max}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(m);
            }
        }

        private static int BakeParticleMeshStats(ParticleSystemRenderer psr, out Vector3 worldCenter, out Vector3 meanWorldNormal)
        {
            return BakeParticleMeshStats(psr, out worldCenter, out meanWorldNormal, out _, Vector3.zero, Vector3.right);
        }

        private static int BakeParticleMeshStats(
            ParticleSystemRenderer psr,
            out Vector3 worldCenter,
            out Vector3 meanWorldNormal,
            out float maxLateralFromRefM,
            Vector3 refPosW,
            Vector3 rightAxisW)
        {
            worldCenter = Vector3.zero;
            meanWorldNormal = Vector3.forward;
            maxLateralFromRefM = 0f;
            if (psr == null) return 0;

            Mesh tmp = new Mesh();
            try
            {
                psr.BakeMesh(tmp, true);
                Vector3[] vs = tmp.vertices;
                Vector3[] ns = tmp.normals;
                if (vs == null || vs.Length == 0)
                    return 0;

                Vector3 sumP = Vector3.zero;
                Vector3 sumN = Vector3.zero;
                for (int i = 0; i < vs.Length; i++)
                {
                    sumP += vs[i];
                    if (ns != null && ns.Length == vs.Length)
                        sumN += ns[i];
                    float lat = Mathf.Abs(Vector3.Dot(vs[i] - refPosW, rightAxisW));
                    if (lat > maxLateralFromRefM) maxLateralFromRefM = lat;
                }
                worldCenter = sumP / vs.Length;
                if (sumN.sqrMagnitude > 1e-6f)
                    meanWorldNormal = sumN.normalized;
                return vs.Length;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmp);
            }
        }

        private static int BakeAllTrailsVertexCount(PlayableCumEffectController cumCtrl)
        {
            return cumCtrl != null ? cumCtrl.ActiveDripRivuletVertexCount : 0;
        }

        private static Vector3 ComputeBakedWorldCenter(SkinnedMeshRenderer smr)
        {
            if (smr == null || smr.sharedMesh == null) return Vector3.zero;
            Mesh tmp = new Mesh();
            try
            {
                smr.BakeMesh(tmp, true);
                Vector3[] vs = tmp.vertices;
                if (vs == null || vs.Length == 0) return Vector3.zero;
                Matrix4x4 l2w = smr.transform.localToWorldMatrix;
                Bounds b = new Bounds(l2w.MultiplyPoint3x4(vs[0]), Vector3.zero);
                for (int i = 1; i < vs.Length; i++) b.Encapsulate(l2w.MultiplyPoint3x4(vs[i]));
                return b.center;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmp);
            }
        }

        private static SkinnedMeshRenderer FindNamedChildSmr(GameObject root, string targetName)
        {
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr != null && string.Equals(smr.name, targetName, StringComparison.OrdinalIgnoreCase))
                    return smr;
            }
            return null;
        }

        private static SkinnedMeshRenderer FindMilltinaBodySmr(GameObject root)
        {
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

        private static Vector3 ComputeCombinedBoundsCenter(SkinnedMeshRenderer a, SkinnedMeshRenderer b)
        {
            Bounds combined = new Bounds();
            bool hasAny = false;
            SkinnedMeshRenderer[] list = { a, b };
            foreach (var smr in list)
            {
                if (smr == null || smr.sharedMesh == null) continue;
                Mesh tmp = new Mesh();
                try
                {
                    smr.BakeMesh(tmp, true);
                    Matrix4x4 l2w = smr.transform.localToWorldMatrix;
                    foreach (Vector3 v in tmp.vertices)
                    {
                        Vector3 w = l2w.MultiplyPoint3x4(v);
                        if (!hasAny) { combined = new Bounds(w, Vector3.zero); hasAny = true; }
                        else combined.Encapsulate(w);
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tmp);
                }
            }
            return combined.center;
        }

        private static int FindNearestVertexIndex(Vector3 pointW, Vector3[] vertsW, List<int> candidateIndices)
        {
            int best = candidateIndices[0];
            float bestSqr = float.MaxValue;
            for (int k = 0; k < candidateIndices.Count; k++)
            {
                int idx = candidateIndices[k];
                float d = (vertsW[idx] - pointW).sqrMagnitude;
                if (d < bestSqr)
                {
                    bestSqr = d;
                    best = idx;
                }
            }
            return best;
        }

        private static void SaveOrReplaceMeshAsset(Mesh mesh, string assetPath)
        {
            if (AssetDatabase.LoadAssetAtPath<Mesh>(assetPath) != null)
                AssetDatabase.DeleteAsset(assetPath);
            AssetDatabase.CreateAsset(mesh, assetPath);
            AssetDatabase.SaveAssets();
        }
    }
}
#endif
