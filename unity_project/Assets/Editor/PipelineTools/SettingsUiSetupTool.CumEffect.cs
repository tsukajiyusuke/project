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
        public const string CumMilkParticleMaterialPath = "Assets/GameCharacters/Common/Cum/GPZ_Milk_Particle.mat";
        public const string CumMilkTrailMaterialPath = "Assets/GameCharacters/Common/Cum/GPZ_Milk_Trail.mat";
        public const string CumViscousDropletMeshPath = "Assets/GameCharacters/Common/Cum/Generated/GPZ_ViscousDroplet.asset";
        public const string CumViscousJetSlugMeshPath = "Assets/GameCharacters/Common/Cum/Generated/GPZ_ViscousJetSlug.asset";
        public const string CumAnimProfilePath = "Assets/GameCharacters/Common/Cum/GPZ_Cum_AnimProfile.asset";
        public const string CumExecClipPath = "Assets/GameCharacters/Common/Cum/Clips/GPZ_Cum_Exec.anim";
        public const string CumStayClipPath = "Assets/GameCharacters/Common/Cum/Clips/GPZ_Cum_Stay.anim";
        public const string CumClearClipPath = "Assets/GameCharacters/Common/Cum/Clips/GPZ_Cum_Clear.anim";
        public const string CumPartnerPrefabPath = "Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab";

        /// <summary>
        /// Builds OpenXR-native GPZ_Cum viscous fluid assets (VRGame/URP/CumLiquidParticle materials,
        /// procedural 3D droplet &amp; jet-slug meshes, exact GPZ_Cum_Exec/Stay/Clear timing curves),
        /// wires PlayableCumEffectController into MilltinaPlayableScene.unity, and runs full 14-part
        /// quantitative verification. Pass -diagnoseOnly true to verify without modifying assets or scene.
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
                    Material particleMat = BuildOrUpdateCumParticleMaterial(CumMilkParticleMaterialPath, "GPZ_Milk_Particle", isTrailRibbon: false);
                    Material trailMat = BuildOrUpdateCumParticleMaterial(CumMilkTrailMaterialPath, "GPZ_Milk_Trail", isTrailRibbon: true);
                    Mesh dropletMesh = BuildViscousDropletMesh();
                    Mesh jetSlugMesh = BuildViscousJetSlugMesh();
                    profile = BuildOrUpdateCumAnimProfile(particleMat, trailMat, dropletMesh, jetSlugMesh);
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
            if (fbxImporter != null)
            {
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
            }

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

        private static GPZCumAnimationProfile BuildOrUpdateCumAnimProfile(
            Material particleMat,
            Material trailMat,
            Mesh dropletMesh,
            Mesh jetSlugMesh)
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

            prof.particleLiquidMaterial = particleMat;
            prof.particleTrailMaterial = trailMat;
            prof.viscousDropletMesh = dropletMesh;
            prof.viscousJetSlugMesh = jetSlugMesh;
            prof.execPhase = ExtractPhaseCurves(execClip);
            prof.stayPhase = ExtractPhaseCurves(stayClip);
            prof.clearPhase = ExtractPhaseCurves(clearClip);

            EditorUtility.SetDirty(prof);
            AssetDatabase.SaveAssets();
            Debug.Log($"CUM_EFFECT_PROFILE: Saved {CumAnimProfilePath} Exec={prof.execPhase.durationSec:F2}s Stay={prof.stayPhase.durationSec:F2}s Clear={prof.clearPhase.durationSec:F2}s ViscousAssets={prof.HasViscousParticleAssets}");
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

            // Test 1: Asset & Material completeness gate (VRGame/URP/CumLiquidParticle + Droplet/JetSlug meshes + CPU-readable collision/GPZ mask assets)
            bool hasMatCap = profile != null
                && profile.particleLiquidMaterial != null && profile.particleLiquidMaterial.GetTexture("_MatCapTex") != null
                && profile.particleTrailMaterial != null && profile.particleTrailMaterial.GetTexture("_MatCapTex") != null;
            bool shaderOk = profile != null
                && profile.particleLiquidMaterial != null && profile.particleLiquidMaterial.shader != null && string.Equals(profile.particleLiquidMaterial.shader.name, "VRGame/URP/CumLiquidParticle", StringComparison.Ordinal)
                && profile.particleTrailMaterial != null && profile.particleTrailMaterial.shader != null && string.Equals(profile.particleTrailMaterial.shader.name, "VRGame/URP/CumLiquidParticle", StringComparison.Ordinal)
                && profile.particleLiquidMaterial.renderQueue == 3005
                && profile.particleTrailMaterial.renderQueue == 3005;
            bool particleAssetsOk = profile != null
                && profile.HasViscousParticleAssets
                && profile.viscousDropletMesh != null && profile.viscousDropletMesh.vertexCount >= 50
                && profile.viscousJetSlugMesh != null && profile.viscousJetSlugMesh.vertexCount >= 50;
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
            Debug.Log($"CUM_EFFECT_TEST: Test1_AssetGate={(matOk && durOk ? "PASS" : "FAIL")} isComp={(profile?.IsComplete ?? false)} viscousAssets={particleAssetsOk} ctrlHas={cumCtrl.HasCompleteAssets} matCap={hasMatCap} shader={(profile?.particleLiquidMaterial?.shader?.name ?? "NULL")} readable=(body:{millBodyReadable}[{millBodyAsset}],face:{millFaceReadable},partner:{partnerReadable}[{partnerAsset}],gpzMask:{breastMaskReadable}) exec={cumCtrl.ExecDurationSec:F2}s stay={cumCtrl.StayDurationSec:F2}s clear={cumCtrl.ClearDurationSec:F2}s");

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

            // Test 4: Right Stick Click Clear (0.8s smooth fade -> None, all renderers cleared) + Menu/VR-KB input guard
            var menuInputPlace = UnityEngine.Object.FindFirstObjectByType<SettingsMenuInputAndPlacement>(FindObjectsInactive.Include);
            bool guardPcAllowed = !cumCtrl.ShouldBlockClearShortcutInput(isKeyboardInput: true, vrActiveOverride: false);
            bool guardVrKbBlocked = cumCtrl.ShouldBlockClearShortcutInput(isKeyboardInput: true, vrActiveOverride: true);
            bool guardVrStickAllowed = !cumCtrl.ShouldBlockClearShortcutInput(isKeyboardInput: false, vrActiveOverride: true);
            bool guardMenuOpenBlocked = true;
            if (menuInputPlace != null)
            {
                bool origMenuOpen = menuInputPlace.IsOpen;
                try
                {
                    menuInputPlace.SetMenuOpen(true, reposition: false);
                    guardMenuOpenBlocked = cumCtrl.ShouldBlockClearShortcutInput(isKeyboardInput: false, vrActiveOverride: true)
                        && cumCtrl.ShouldBlockClearShortcutInput(isKeyboardInput: true, vrActiveOverride: false);
                }
                finally
                {
                    menuInputPlace.SetMenuOpen(origMenuOpen, reposition: false);
                }
            }
            bool inputGuardOk = guardPcAllowed && guardVrKbBlocked && guardVrStickAllowed && guardMenuOpenBlocked;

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
            bool test4Pass = clearStarted && midClearOk && endClearOk && inputGuardOk;
            Debug.Log($"CUM_EFFECT_TEST: Test4_RightStickClear={(test4Pass ? "PASS" : "FAIL")} startA={alphaAtStartClear:F2} midA={alphaAtMidClear:F2} endPhase={cumCtrl.Phase} blobs={cumCtrl.ActiveBlobCount} trails={cumCtrl.ActiveDripTrailCount} vis={cumCtrl.IsVisible} guardOk={inputGuardOk}(pc={guardPcAllowed},vrKbBlk={guardVrKbBlocked},vrStick={guardVrStickAllowed},menuBlk={guardMenuOpenBlocked})");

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
            bool allVariantsOk = profile != null && profile.HasViscousParticleAssets;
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
            float m0RootFwdCm = 0f, m1RootFwdCm = 0f, m0RelFwdCm = 0f, m1RelFwdCm = 0f, m0RootLatCm = 0f, m1RootLatCm = 0f, m0BlobLatCm = 0f, m1BlobLatCm = 0f;
            float m0MaxStepMs = 0f, m1MaxStepMs = 0f, m0AvgStepMs = 0f, m1AvgStepMs = 0f;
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
                            double stepMsSum = 0.0;
                            float maxStepMs = 0f;
                            var swStep = new System.Diagnostics.Stopwatch();
                            for (int f = 0; f < 170; f++)
                            {
                                float clipT = (f * dt) % Mathf.Max(0.1f, kClip.length);
                                kClip.SampleAnimation(sbChk.gameObject, clipT);
                                kneelCtrl.SyncKneelStateUpdate(dummyOwner, m, clipT / Mathf.Max(0.1f, kClip.length));
                                kneelCtrl.StepPreSoftBody(dt);
                                gpzLive.ApplyGPZContactsToRenderer();
                                if (plugVis != null) plugVis.StepPlugVisualSync();
                                swStep.Restart();
                                if (f == 4) cumCtrl.TriggerCum();
                                cumCtrl.StepSimulation(dt);
                                swStep.Stop();
                                float ms = (float)swStep.Elapsed.TotalMilliseconds;
                                if (f >= 4)
                                {
                                    stepMsSum += ms;
                                    if (ms > maxStepMs) maxStepMs = ms;
                                }
                                if (cumCtrl.LastNozzleUsedCleavageRootSpread) sawRootSpread = true;
                            }
                            float avgStepMs = (float)(stepMsSum / 166.0);
                            cumCtrl.CountMilltinaFrontVsBackBlobs(out int fc, out int bc, out _, out _);
                            cumCtrl.CountMilltinaLeftRightCleavageBlobs(out int lc, out int rc, out float meanDistCm);
                            cumCtrl.CountMilltinaTopVisibleCleavageBlobs(out int topVis, out int totMill, out float dyCm, out float upY);
                            float sErrMm = cumCtrl.ComputeMaxAttachedBlobSurfaceErrorMeters() * 1000f;
                            Vector3 kChFwd = sbChk.chestBone != null && sbChk.chestBone.forward.sqrMagnitude > 1e-6f ? sbChk.chestBone.forward.normalized : Vector3.forward;
                            Vector3 kChRight = sbChk.chestBone != null && sbChk.chestBone.right.sqrMagnitude > 1e-6f ? sbChk.chestBone.right.normalized : Vector3.right;
                            Vector3 kBMid = (sbChk.breastLeft != null && sbChk.breastRight != null) ? 0.5f * (sbChk.breastLeft.position + sbChk.breastRight.position) : (sbChk.chestBone != null ? sbChk.chestBone.position : Vector3.zero);
                            float rFwdCm = Vector3.Dot(cumCtrl.LastCleavageRootWorldPos - kBMid, kChFwd) * 100f;
                            float rLatCm = Vector3.Dot(cumCtrl.LastCleavageRootWorldPos - kBMid, kChRight) * 100f;
                            float bFwdCm = Vector3.Dot(cumCtrl.ActiveMilltinaLiquidCenterWorld - kBMid, kChFwd) * 100f;
                            float bLatCm = Vector3.Dot(cumCtrl.ActiveMilltinaLiquidCenterWorld - kBMid, kChRight) * 100f;
                            float relFwdCm = bFwdCm - rFwdCm;
                            if (m == 0)
                            {
                                m0Front = fc; m0Back = bc; m0Plug = cumCtrl.ActivePlugBlobCount; m0Partner = cumCtrl.ActivePartnerBlobCount;
                                m0Left = lc; m0Right = rc; m0MeanDistCm = meanDistCm; m0SurfErrMm = sErrMm; m0RootSpread = sawRootSpread;
                                m0TopVis = topVis; m0Tot = totMill; m0DyCm = dyCm; m0UpY = upY;
                                m0RootFwdCm = rFwdCm; m0RelFwdCm = relFwdCm; m0RootLatCm = rLatCm; m0BlobLatCm = bLatCm;
                                m0MaxStepMs = maxStepMs; m0AvgStepMs = avgStepMs;
                            }
                            else
                            {
                                m1Front = fc; m1Back = bc; m1Plug = cumCtrl.ActivePlugBlobCount; m1Partner = cumCtrl.ActivePartnerBlobCount;
                                m1Left = lc; m1Right = rc; m1MeanDistCm = meanDistCm; m1SurfErrMm = sErrMm; m1RootSpread = sawRootSpread;
                                m1TopVis = topVis; m1Tot = totMill; m1DyCm = dyCm; m1UpY = upY;
                                m1RootFwdCm = rFwdCm; m1RelFwdCm = relFwdCm; m1RootLatCm = rLatCm; m1BlobLatCm = bLatCm;
                                m1MaxStepMs = maxStepMs; m1AvgStepMs = avgStepMs;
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
            Debug.Log($"CUM_EFFECT_TEST: Test13_KneelM0M1CleavageRootSpread={(test13Pass ? "PASS" : "FAIL")} M0=(root:{m0RootSpread},front:{m0Front}[L:{m0Left},R:{m0Right}],topVis:{m0TopVis}/{m0Tot},dy:{m0DyCm:+0.0;-0.0}cm,upY:{m0UpY:F2},rFwd:{m0RootFwdCm:+0.0;-0.0}cm,rLat:{m0RootLatCm:+0.0;-0.0}cm,bLat:{m0BlobLatCm:+0.0;-0.0}cm,relFwd:{m0RelFwdCm:+0.0;-0.0}cm,back:{m0Back},dist:{m0MeanDistCm:F1}cm,err:{m0SurfErrMm:F2}mm,plug:{m0Plug},partner:{m0Partner},stepMs:avg={m0AvgStepMs:F2}/max={m0MaxStepMs:F2}) M1=(root:{m1RootSpread},front:{m1Front}[L:{m1Left},R:{m1Right}],topVis:{m1TopVis}/{m1Tot},dy:{m1DyCm:+0.0;-0.0}cm,upY:{m1UpY:F2},rFwd:{m1RootFwdCm:+0.0;-0.0}cm,rLat:{m1RootLatCm:+0.0;-0.0}cm,bLat:{m1BlobLatCm:+0.0;-0.0}cm,relFwd:{m1RelFwdCm:+0.0;-0.0}cm,back:{m1Back},dist:{m1MeanDistCm:F1}cm,err:{m1SurfErrMm:F2}mm,plug:{m1Plug},partner:{m1Partner},stepMs:avg={m1AvgStepMs:F2}/max={m1MaxStepMs:F2})");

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
            Camera cam = null;
            GameObject tempPlugGo = null;
            GameObject plugAxisGo = null;
            Material tempPlugMat = null;
            GPZOpenXRContactBridge gpzGpu = null;
            Transform origPlugTf = null;
            bool hasOrigPlugTf = false;
            RenderTexture rt = null;
            Texture2D texBase = null, texJet = null, texPoolMid = null, texPool = null, texPlugBase = null, texPlugWrap = null, texClear = null, texKneelTopBase = null, texKneelTopPool = null;
            Texture2D texKneelM0Exec = null, texKneelM1Exec = null, texKneelM1Base = null, texKneelM1Pool = null, texKneelSheet = null;
            string kneelSheetOutArg = GetArg("-kneelSheetOut", string.Empty);

            var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            float savedScale = rp != null ? rp.renderScale : 1f;
            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            Shader cutoutFallback = Shader.Find("Hidden/lilToonCutout") ?? Shader.Find("Universal Render Pipeline/Lit");
            var swappedMats = new List<(Material mat, Shader orig, string[] origKeywords)>();
            var swappedMatSet = new HashSet<Material>();
            var forcedSmrs = new List<(SkinnedMeshRenderer smr, bool pf, bool po)>();

            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                if (rp != null) rp.renderScale = 1.0f;

                EditorSceneManager.OpenScene(CumPlayableScenePath, OpenSceneMode.Single);
                var cumCtrl = UnityEngine.Object.FindFirstObjectByType<PlayableCumEffectController>(FindObjectsInactive.Include);
                var menuCtrlGpu = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var sb = UnityEngine.Object.FindFirstObjectByType<SoftBodyBreastController>(FindObjectsInactive.Exclude);
                gpzGpu = UnityEngine.Object.FindFirstObjectByType<GPZOpenXRContactBridge>(FindObjectsInactive.Exclude);
                if (cumCtrl == null || sb == null)
                    throw new InvalidOperationException("Missing PlayableCumEffectController or SoftBodyBreastController.");
                if (menuCtrlGpu != null)
                    menuCtrlGpu.SelectScene(PlayableCumEffectController.SceneIndexLap);
                if (gpzGpu != null)
                    gpzGpu.ApplyGPZContactsToRenderer();

                // RTX 50-series GPU TDR & EditMode Frozen-Skinning Guard:
                // Swap ONLY lilToon Transparent shaders to Hidden/lilToonCutout in memory (NEVER CumLiquidParticle or PlugMosaicOverlay)
                // and force SkinnedMeshRenderer matrix recalculation across all active SMRs.
                var allRenderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                for (int ri = 0; ri < allRenderers.Length; ri++)
                {
                    var r = allRenderers[ri];
                    if (r == null) continue;
                    if (r is SkinnedMeshRenderer smr)
                    {
                        forcedSmrs.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                        smr.forceMatrixRecalculationPerRender = true;
                        smr.updateWhenOffscreen = true;
                    }
                    if (cutoutFallback != null)
                    {
                        var mats = r.sharedMaterials;
                        for (int mi = 0; mi < mats.Length; mi++)
                        {
                            var m = mats[mi];
                            if (m != null && m.shader != null
                                && m.shader.name.IndexOf("lilToon", StringComparison.OrdinalIgnoreCase) >= 0
                                && m.shader.name.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0
                                && swappedMatSet.Add(m))
                            {
                                swappedMats.Add((m, m.shader, m.shaderKeywords));
                                m.shader = cutoutFallback;
                            }
                        }
                    }
                }

                Vector3 chestCenter = (sb.breastLeft != null && sb.breastRight != null)
                    ? 0.5f * (sb.breastLeft.position + sb.breastRight.position)
                    : (sb.chestBone != null ? sb.chestBone.position : new Vector3(0f, 0.84f, 0f));

                camGo = new GameObject("CumGpuVerifyCam");
                cam = camGo.AddComponent<Camera>();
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
                origPlugTf = gpzGpu != null ? gpzGpu.worldPlugTransform : null;
                hasOrigPlugTf = gpzGpu != null;
                tempPlugGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                tempPlugGo.name = "CumGpuTempPlug";
                tempPlugMat = null;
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
                plugAxisGo = new GameObject("CumGpuTempPlugAxis");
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
                    hasOrigPlugTf = false;
                }
                UnityEngine.Object.DestroyImmediate(plugAxisGo);
                plugAxisGo = null;
                UnityEngine.Object.DestroyImmediate(tempPlugGo);
                tempPlugGo = null;
                if (tempPlugMat != null)
                {
                    UnityEngine.Object.DestroyImmediate(tempPlugMat);
                    tempPlugMat = null;
                }

                // 4. Clear (Right Stick Click / R key -> 0.85s -> None)
                cumCtrl.TriggerClear();
                for (int f = 0; f < 55; f++) cumCtrl.StepSimulation(1f / 60f);
                texClear = Capture();

                // 5. Kneel M0 & M1 Overhead Top-Down GPU Visibility & Well-Up Verification ("上から見た胸の谷間の付け根から湧き上がり"!)
                int kneelTopDiffPx = 0;
                int kneelM0ExecDiffPx = 0;
                int kneelM1TopDiffPx = 0;
                var kneelGpu = sb.GetComponent<KneelUprightPartnerController>() ?? sb.GetComponentInChildren<KneelUprightPartnerController>(true);
                var plugVisGpu = sb.GetComponent<RuntimePlugVisualController>() ?? sb.GetComponentInChildren<RuntimePlugVisualController>(true);
                if (kneelGpu != null && gpzGpu != null && menuCtrlGpu != null)
                {
                    var dummyGpuOwner = ScriptableObject.CreateInstance<SelfHandBreastStateBehaviour>();
                    var origModeGpu = gpzGpu.activeSocketMode;
                    string[] kClipPaths =
                    {
                        "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_001.anim",
                        "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_002.anim",
                    };
                    try
                    {
                        menuCtrlGpu.SelectScene(PlayableCumEffectController.SceneIndexKneel);
                        gpzGpu.activeSocketMode = CleavageSocketMode.Vertical;

                        int motionCapCount = !string.IsNullOrEmpty(kneelSheetOutArg) ? 2 : 1;
                        for (int km = 0; km < motionCapCount; km++)
                        {
                            AnimationClip kClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(kClipPaths[km]);
                            if (kClip == null) continue;

                            kneelGpu.RegisterKneelStateEnter(dummyGpuOwner, km, 0f);
                            cumCtrl.ResetImmediate();

                            void ForceRefreshKneelSmrs(out SkinnedMeshRenderer[] smrs, out bool[] pForce, out bool[] pOff)
                            {
                                smrs = sb.transform.root.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                                pForce = new bool[smrs.Length];
                                pOff = new bool[smrs.Length];
                                for (int si = 0; si < smrs.Length; si++)
                                {
                                    pForce[si] = smrs[si].forceMatrixRecalculationPerRender;
                                    pOff[si] = smrs[si].updateWhenOffscreen;
                                    smrs[si].forceMatrixRecalculationPerRender = true;
                                    smrs[si].updateWhenOffscreen = true;
                                    smrs[si].enabled = false;
                                    smrs[si].enabled = true;
                                }
                            }

                            void RestoreKneelSmrs(SkinnedMeshRenderer[] smrs, bool[] pForce, bool[] pOff)
                            {
                                for (int si = 0; si < smrs.Length; si++)
                                {
                                    smrs[si].forceMatrixRecalculationPerRender = pForce[si];
                                    smrs[si].updateWhenOffscreen = pOff[si];
                                }
                            }

                            void AimOverheadCleavageCamera(out Vector3 targetOut, out Vector3 vpOut)
                            {
                                Vector3 kMid = (sb.breastLeft != null && sb.breastRight != null)
                                    ? 0.5f * (sb.breastLeft.position + sb.breastRight.position)
                                    : chestCenter;
                                Vector3 kFwd = sb.chestBone != null ? sb.chestBone.forward.normalized : fwd;
                                targetOut = cumCtrl.LastCleavageRootWorldPos != Vector3.zero
                                    ? Vector3.Lerp(cumCtrl.LastCleavageRootWorldPos, cumCtrl.ActiveMilltinaBlobCount > 0 ? cumCtrl.ActiveMilltinaLiquidCenterWorld : cumCtrl.LastCleavageRootWorldPos, 0.35f)
                                    : (kMid + kFwd * 0.085f + Vector3.up * 0.050f);
                                Vector3 topCamPos = targetOut + Vector3.up * 0.25f + kFwd * 0.19f;
                                cam.transform.SetPositionAndRotation(topCamPos, Quaternion.LookRotation(targetOut - topCamPos, Vector3.up));
                                vpOut = cam.WorldToViewportPoint(targetOut);
                            }

                            // Step Exec & capture overhead frame at t=0.28s (active well-up surge from cleavage root!) and Stay @ f=169
                            for (int f = 0; f < 170; f++)
                            {
                                float clipT = (f * (1f / 60f)) % Mathf.Max(0.1f, kClip.length);
                                kClip.SampleAnimation(sb.gameObject, clipT);
                                kneelGpu.SyncKneelStateUpdate(dummyGpuOwner, km, clipT / Mathf.Max(0.1f, kClip.length));
                                kneelGpu.StepPreSoftBody(1f / 60f);
                                gpzGpu.ApplyGPZContactsToRenderer();
                                if (plugVisGpu != null) plugVisGpu.StepPlugVisualSync();
                                if (f == 4) cumCtrl.TriggerCum();
                                cumCtrl.StepSimulation(1f / 60f);

                                if (f == 21 && !string.IsNullOrEmpty(kneelSheetOutArg))
                                {
                                    GameObject kPartnerMid = kneelGpu.ActivePartnerInstance;
                                    bool prevPartnerMid = kPartnerMid != null && kPartnerMid.activeSelf;
                                    if (kPartnerMid != null) kPartnerMid.SetActive(false);
                                    ForceRefreshKneelSmrs(out var mSmrs, out var mPf, out var mPo);
                                    AimOverheadCleavageCamera(out _, out _);
                                    cam.Render();
                                    Texture2D execTex = Capture();
                                    if (km == 0) texKneelM0Exec = execTex;
                                    else texKneelM1Exec = execTex;
                                    RestoreKneelSmrs(mSmrs, mPf, mPo);
                                    if (kPartnerMid != null) kPartnerMid.SetActive(prevPartnerMid);
                                }
                            }

                            // Hide partner mesh briefly for unobstructed top-down cleavage view (first-person VR standing POV!)
                            GameObject kPartner = kneelGpu.ActivePartnerInstance;
                            bool prevPartnerAct = kPartner != null && kPartner.activeSelf;
                            if (kPartner != null) kPartner.SetActive(false);

                            ForceRefreshKneelSmrs(out var millSmrs, out var prevForceMat, out var prevOffscreen);
                            AimOverheadCleavageCamera(out Vector3 topTarget, out Vector3 kLiqVp);

                            // Warm up 1 render so URP + SMR GPU skinning buffers settle cleanly on the sampled Kneel pose
                            cam.Render();
                            Texture2D poolTex = Capture();
                            cumCtrl.SetLiquidRenderersEnabledForCapture(false);
                            Texture2D baseTex = Capture();
                            cumCtrl.SetLiquidRenderersEnabledForCapture(true);
                            int diffPx = CountDiffPixels(baseTex, poolTex, out float kneelTopLuma);

                            if (km == 0)
                            {
                                texKneelTopPool = poolTex;
                                texKneelTopBase = baseTex;
                                kneelTopDiffPx = diffPx;
                                if (texKneelM0Exec != null)
                                    kneelM0ExecDiffPx = CountDiffPixels(baseTex, texKneelM0Exec, out _);
                            }
                            else
                            {
                                texKneelM1Pool = poolTex;
                                texKneelM1Base = baseTex;
                                kneelM1TopDiffPx = diffPx;
                            }

                            Debug.Log($"CUM_GPU_KNEEL_TOP[M{km}]: diffPx={diffPx}(luma={kneelTopLuma:F1}) blobs={cumCtrl.ActiveBlobCount}(mill={cumCtrl.ActiveMilltinaBlobCount},plug={cumCtrl.ActivePlugBlobCount},rivVerts={cumCtrl.ActiveDripRivuletVertexCount}) root={cumCtrl.LastNozzleUsedCleavageRootSpread} topTarget={topTarget} vp={kLiqVp}");

                            RestoreKneelSmrs(millSmrs, prevForceMat, prevOffscreen);
                            if (kPartner != null) kPartner.SetActive(prevPartnerAct);
                        }

                        if (!string.IsNullOrEmpty(kneelSheetOutArg) && texKneelM0Exec != null && texKneelTopPool != null && texKneelM1Exec != null && texKneelM1Pool != null)
                        {
                            string absSheet = Path.IsPathRooted(kneelSheetOutArg)
                                ? kneelSheetOutArg
                                : Path.GetFullPath(Path.Combine(Application.dataPath, "../..", kneelSheetOutArg));
                            string sheetDir = Path.GetDirectoryName(absSheet);
                            if (!string.IsNullOrEmpty(sheetDir)) Directory.CreateDirectory(sheetDir);

                            // 2x2 Overhead Sheet: TopLeft=M0 Well-Up(0.28s), TopRight=M0 Stay, BotLeft=M1 Well-Up(0.28s), BotRight=M1 Stay
                            texKneelSheet = new Texture2D(W * 2, H * 2, TextureFormat.RGB24, false);
                            texKneelSheet.SetPixels32(0, H, W, H, texKneelM0Exec.GetPixels32());
                            texKneelSheet.SetPixels32(W, H, W, H, texKneelTopPool.GetPixels32());
                            texKneelSheet.SetPixels32(0, 0, W, H, texKneelM1Exec.GetPixels32());
                            texKneelSheet.SetPixels32(W, 0, W, H, texKneelM1Pool.GetPixels32());
                            texKneelSheet.Apply(false, false);
                            File.WriteAllBytes(absSheet, texKneelSheet.EncodeToPNG());
                            Debug.Log($"CUM_GPU_KNEEL_SHEET: saved='{absSheet}' m0ExecDiff={kneelM0ExecDiffPx} m0StayDiff={kneelTopDiffPx} m1StayDiff={kneelM1TopDiffPx}");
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
                ShaderUtil.allowAsyncCompilation = prevAsync;
                if (rp != null) rp.renderScale = savedScale;
                if (hasOrigPlugTf && gpzGpu != null)
                {
                    gpzGpu.worldPlugTransform = origPlugTf;
                    gpzGpu.ApplyGPZContactsToRenderer();
                }
                for (int si = 0; si < forcedSmrs.Count; si++)
                {
                    var (smr, pf, po) = forcedSmrs[si];
                    if (smr != null)
                    {
                        smr.forceMatrixRecalculationPerRender = pf;
                        smr.updateWhenOffscreen = po;
                    }
                }
                for (int mi = 0; mi < swappedMats.Count; mi++)
                {
                    var (m, orig, origKeywords) = swappedMats[mi];
                    if (m != null && orig != null)
                    {
                        m.shader = orig;
                        if (origKeywords != null) m.shaderKeywords = origKeywords;
                    }
                }
                RenderTexture.active = null;
                if (cam != null) cam.targetTexture = null;
                if (plugAxisGo != null) UnityEngine.Object.DestroyImmediate(plugAxisGo);
                if (tempPlugGo != null) UnityEngine.Object.DestroyImmediate(tempPlugGo);
                if (tempPlugMat != null) UnityEngine.Object.DestroyImmediate(tempPlugMat);
                if (texBase != null) UnityEngine.Object.DestroyImmediate(texBase);
                if (texJet != null) UnityEngine.Object.DestroyImmediate(texJet);
                if (texPoolMid != null) UnityEngine.Object.DestroyImmediate(texPoolMid);
                if (texPool != null) UnityEngine.Object.DestroyImmediate(texPool);
                if (texPlugBase != null) UnityEngine.Object.DestroyImmediate(texPlugBase);
                if (texPlugWrap != null) UnityEngine.Object.DestroyImmediate(texPlugWrap);
                if (texClear != null) UnityEngine.Object.DestroyImmediate(texClear);
                if (texKneelTopBase != null) UnityEngine.Object.DestroyImmediate(texKneelTopBase);
                if (texKneelTopPool != null) UnityEngine.Object.DestroyImmediate(texKneelTopPool);
                if (texKneelM0Exec != null) UnityEngine.Object.DestroyImmediate(texKneelM0Exec);
                if (texKneelM1Exec != null) UnityEngine.Object.DestroyImmediate(texKneelM1Exec);
                if (texKneelM1Base != null) UnityEngine.Object.DestroyImmediate(texKneelM1Base);
                if (texKneelM1Pool != null) UnityEngine.Object.DestroyImmediate(texKneelM1Pool);
                if (texKneelSheet != null) UnityEngine.Object.DestroyImmediate(texKneelSheet);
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
