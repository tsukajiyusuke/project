using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using uLipSync;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRGame.SoftBody;
using Debug = UnityEngine.Debug;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Reusable, parameterized Workflow B (Japanese uLipSync) pipeline tool:
    ///   1. InspectLipsyncEnvironmentBatch: inspects character face BlendShapes, materials, and uLipSync API/profiles.
    ///   2. BakeAudioToLipsyncBatch: converts raw audio (assets_raw/audio_jp/) to deterministic PCM WAV,
    ///      bakes uLipSync BakedData + Japanese vowel AnimationClip (あ, い, う, え, お), verifies quantitative
    ///      metrics (material gate, vowel BlendShape mesh displacement, active frame coverage, smoothness),
    ///      and exports artifacts into assets_ready/lipsync/<clipId>/.
    ///   3. RecordLipsyncPreviewBatch: renders a 2x1 (Front + 3/4) face close-up H.264 MP4 preview with
    ///      synchronized AAC audio muxed via ffmpeg (RTX 50-series TDR & frozen-skinning guards included).
    /// </summary>
    public static class LipsyncPipelineTool
    {
        private const string DefaultPrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab";
        private const string DefaultScenePath = "Assets/Scenes/MilltinaMotionTest.unity";
        private const string DefaultProfilePath = "Packages/com.hecomi.ulipsync/Assets/Profiles/uLipSync-Profile-Sample-Female.asset";
        private const string DefaultUnityOutFolder = "Assets/GameCharacters/Common/Lipsync/Samples";
        private const string DefaultFfmpegPath = @"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe";

        private static readonly (string phoneme, string blendShape, string label)[] JapaneseVowelMap =
        {
            ("A", "あ", "A"),
            ("I", "い", "I"),
            ("U", "う", "U"),
            ("E", "え", "E"),
            ("O", "お", "O"),
        };

        // ------------------------------------------------------------------
        // 1. Environment & BlendShape Inspection
        // ------------------------------------------------------------------
        public static void InspectLipsyncEnvironmentBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string prefabPath = GetArg(args, "-prefabPath", DefaultPrefabPath);

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null)
                    throw new FileNotFoundException("Prefab not found: " + prefabPath);

                VerifyMaterialsAndFindFaceSmr(prefab, out SkinnedMeshRenderer faceSmr, out int matsWithTex, out int matsTotal, out int errShaders);
                string facePath = faceSmr != null ? GetRelativePath(prefab.transform, faceSmr.transform) : "";
                int bsCount = faceSmr != null && faceSmr.sharedMesh != null ? faceSmr.sharedMesh.blendShapeCount : 0;

                var vowelIndices = new List<string>();
                if (faceSmr != null && faceSmr.sharedMesh != null)
                {
                    foreach (var m in JapaneseVowelMap)
                    {
                        int idx = faceSmr.sharedMesh.GetBlendShapeIndex(m.blendShape);
                        vowelIndices.Add($"{m.phoneme}:{m.blendShape}={idx}");
                    }
                }

                var profile = AssetDatabase.LoadAssetAtPath<Profile>(DefaultProfilePath);
                string phonemes = profile != null ? string.Join(",", profile.GetPhonemeNames()) : "NONE";

                Debug.Log($"LIPSYNC_INSPECT: Prefab={prefabPath} MatsWithTex={matsWithTex}/{matsTotal} ErrShaders={errShaders} FaceSMR={facePath} TotalBS={bsCount}");
                Debug.Log($"LIPSYNC_INSPECT: VowelMap=[{string.Join(", ", vowelIndices)}] DefaultProfilePhonemes=[{phonemes}]");

                string json = "{"
                    + $"\"prefab\":\"{EscapeJson(prefabPath)}\","
                    + $"\"mats_with_tex\":{matsWithTex},\"mats_total\":{matsTotal},\"err_shaders\":{errShaders},"
                    + $"\"face_smr\":\"{EscapeJson(facePath)}\",\"face_bs_count\":{bsCount},"
                    + $"\"profile_loaded\":{(profile != null ? "true" : "false")}"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
            }
            catch (Exception ex)
            {
                Debug.LogError("LIPSYNC_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        // ------------------------------------------------------------------
        // 1.1 Dump Categorized Face BlendShapes (Sections + Presets)
        // ------------------------------------------------------------------
        public static void DumpFaceBlendShapesBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string prefabPath = GetArg(args, "-prefabPath", DefaultPrefabPath);
                string outRel = GetArg(args, "-outFile", "work_unity/milltina_face_blendshapes.txt");

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null) throw new FileNotFoundException("Prefab not found: " + prefabPath);

                VerifyMaterialsAndFindFaceSmr(prefab, out SkinnedMeshRenderer faceSmr, out _, out _, out _);
                if (faceSmr == null || faceSmr.sharedMesh == null)
                    throw new InvalidOperationException("Face SMR not found");

                Mesh mesh = faceSmr.sharedMesh;
                int count = mesh.blendShapeCount;
                var sb = new StringBuilder();
                var sections = new List<string>();
                string curSection = "(HEADER/VISEME)";
                int secStart = 0;

                for (int i = 0; i < count; i++)
                {
                    string name = mesh.GetBlendShapeName(i);
                    if (name.StartsWith("-----") || name.StartsWith("====") || name.Contains("----------"))
                    {
                        sections.Add($"{secStart}..{i - 1}:{curSection}({i - secStart})");
                        curSection = name.Trim('-', '=', ' ');
                        secStart = i;
                        sb.AppendLine();
                        sb.AppendLine($"=== [{i}] {name} ===");
                    }
                    else
                    {
                        sb.AppendLine($"  {i}: {name}");
                    }
                }
                sections.Add($"{secStart}..{count - 1}:{curSection}({count - secStart})");

                string outAbs = Path.GetFullPath(Path.Combine(projectRoot, outRel));
                Directory.CreateDirectory(Path.GetDirectoryName(outAbs));
                File.WriteAllText(outAbs, sb.ToString(), Encoding.UTF8);

                Debug.Log($"LIPSYNC_BS_SECTIONS: Total={count} Sections=[{string.Join(" | ", sections)}]");
                Debug.Log("RESULT_JSON:{\"total_bs\":" + count + ",\"out_file\":\"" + EscapeJson(outRel) + "\"}");
            }
            catch (Exception ex)
            {
                Debug.LogError("LIPSYNC_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        // ------------------------------------------------------------------
        // 1.2 Face BlendShape Normal & Material Lighting Diagnostic
        // ------------------------------------------------------------------
        public static void InspectFaceLightingNormalsBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string prefabPath = GetArg(args, "-prefabPath", DefaultPrefabPath);
                string fbxPath = GetArg(args, "-fbxPath", "Assets/GameCharacters/Milltina/Milltina_kisekae.fbx");

                var mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                if (mi != null)
                {
                    Debug.Log($"LIPSYNC_NORMALS_DIAG: FBX={fbxPath} importNormals={mi.importNormals} importBlendShapeNormals={mi.importBlendShapeNormals} normalCalculationMode={mi.normalCalculationMode} importTangents={mi.importTangents}");
                }

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null) throw new FileNotFoundException("Prefab not found: " + prefabPath);

                VerifyMaterialsAndFindFaceSmr(prefab, out SkinnedMeshRenderer faceSmr, out _, out _, out _);
                if (faceSmr == null || faceSmr.sharedMesh == null)
                    throw new InvalidOperationException("Face SMR not found");

                Mesh mesh = faceSmr.sharedMesh;
                int vCount = mesh.vertexCount;
                Vector3[] dVerts = new Vector3[vCount];
                Vector3[] dNorms = new Vector3[vCount];
                Vector3[] dTangs = new Vector3[vCount];
                Vector3[] baseNorms = mesh.normals;

                // Check deltaNormals on Japanese vowel BlendShapes AND other mouth shapes
                string[] checkShapes = { "あ", "い", "う", "え", "お", "vrc.v_aa", "mouth_a_1" };
                foreach (string sName in checkShapes)
                {
                    int idx = mesh.GetBlendShapeIndex(sName);
                    if (idx < 0) continue;
                    int frames = mesh.GetBlendShapeFrameCount(idx);
                    mesh.GetBlendShapeFrameVertices(idx, frames - 1, dVerts, dNorms, dTangs);

                    float maxVertMm = 0f;
                    float maxNormDelta = 0f;
                    float maxNormAngleDeg = 0f;
                    int nonZeroNormVerts = 0;
                    int movedVerts = 0;
                    int unmovedWithNormDelta = 0;

                    for (int i = 0; i < vCount; i++)
                    {
                        float vm = dVerts[i].magnitude * 1000f;
                        float nm = dNorms[i].magnitude;
                        if (vm > maxVertMm) maxVertMm = vm;
                        if (vm > 0.01f) movedVerts++;
                        if (nm > 1e-4f)
                        {
                            nonZeroNormVerts++;
                            if (vm <= 0.01f) unmovedWithNormDelta++;
                            if (nm > maxNormDelta) maxNormDelta = nm;
                            if (baseNorms != null && i < baseNorms.Length)
                            {
                                Vector3 bn = baseNorms[i].normalized;
                                Vector3 pn = (baseNorms[i] + dNorms[i]).normalized;
                                float ang = Vector3.Angle(bn, pn);
                                if (ang > maxNormAngleDeg) maxNormAngleDeg = ang;
                            }
                        }
                    }

                    Debug.Log($"LIPSYNC_NORMALS_DIAG: Shape={sName}(idx={idx}) maxVert={maxVertMm.ToString("F2", CultureInfo.InvariantCulture)}mm movedVerts={movedVerts} nonZeroNormVerts={nonZeroNormVerts} unmovedWithNormDelta={unmovedWithNormDelta} maxNormDelta={maxNormDelta.ToString("F3", CultureInfo.InvariantCulture)} maxNormAngle={maxNormAngleDeg.ToString("F1", CultureInfo.InvariantCulture)}deg");
                }

                // Also check Milltina_body blendshapes so we know if FBX-level None would affect body/breast shapes
                foreach (var smr in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == faceSmr || smr.sharedMesh == null || smr.sharedMesh.blendShapeCount == 0) continue;
                    Mesh m = smr.sharedMesh;
                    int nzShapes = 0;
                    float peakNorm = 0f;
                    Vector3[] dv = new Vector3[m.vertexCount];
                    Vector3[] dn = new Vector3[m.vertexCount];
                    Vector3[] dt = new Vector3[m.vertexCount];
                    for (int bi = 0; bi < m.blendShapeCount; bi++)
                    {
                        m.GetBlendShapeFrameVertices(bi, m.GetBlendShapeFrameCount(bi) - 1, dv, dn, dt);
                        float mx = 0f;
                        for (int i = 0; i < dn.Length; i++) { float l = dn[i].magnitude; if (l > mx) mx = l; }
                        if (mx > 1e-4f) { nzShapes++; if (mx > peakNorm) peakNorm = mx; }
                    }
                    Debug.Log($"LIPSYNC_NORMALS_DIAG: OtherSMR={smr.name} bsCount={m.blendShapeCount} shapesWithDeltaNormals={nzShapes} peakNormDelta={peakNorm.ToString("F3", CultureInfo.InvariantCulture)}");
                }

                // Inspect face materials (lilToon lighting/shadow/normal properties)
                foreach (var mat in faceSmr.sharedMaterials)
                {
                    if (mat == null) continue;
                    string sh = mat.shader != null ? mat.shader.name : "null";
                    float useShadow = mat.HasProperty("_UseShadow") ? mat.GetFloat("_UseShadow") : -1f;
                    float shadowStr = mat.HasProperty("_ShadowStrength") ? mat.GetFloat("_ShadowStrength") : -1f;
                    float shadowNorm = mat.HasProperty("_ShadowNormalStrength") ? mat.GetFloat("_ShadowNormalStrength") : -1f;
                    float shadowRecv = mat.HasProperty("_ShadowReceive") ? mat.GetFloat("_ShadowReceive") : -1f;
                    float lightMin = mat.HasProperty("_LightMinLimit") ? mat.GetFloat("_LightMinLimit") : -1f;
                    float asUnlit = mat.HasProperty("_AsUnlit") ? mat.GetFloat("_AsUnlit") : -1f;
                    string shadowMask = mat.HasProperty("_ShadowStrengthMask") && mat.GetTexture("_ShadowStrengthMask") != null ? mat.GetTexture("_ShadowStrengthMask").name : "none";
                    string shadowBorderMask = mat.HasProperty("_ShadowBorderMask") && mat.GetTexture("_ShadowBorderMask") != null ? mat.GetTexture("_ShadowBorderMask").name : "none";
                    Debug.Log($"LIPSYNC_NORMALS_DIAG: FaceMat={mat.name} shader={sh} UseShadow={useShadow} ShadowStr={shadowStr} ShadowNormStr={shadowNorm} ShadowRecv={shadowRecv} LightMin={lightMin} AsUnlit={asUnlit} Mask={shadowMask} BorderMask={shadowBorderMask}");
                }

                // Also check if Face SMR casts/receives shadows
                Debug.Log($"LIPSYNC_NORMALS_DIAG: FaceSMR={faceSmr.name} shadowCastingMode={faceSmr.shadowCastingMode} receiveShadows={faceSmr.receiveShadows} probeAnchor={(faceSmr.probeAnchor != null ? faceSmr.probeAnchor.name : "null")} lightProbeUsage={faceSmr.lightProbeUsage}");

                Debug.Log("RESULT_JSON:{\"inspect_normals_done\":true}");
            }
            catch (Exception ex)
            {
                Debug.LogError("LIPSYNC_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        // ------------------------------------------------------------------
        // 1.3 Configure FBX BlendShape Normals & Verify Zero Normal Shift
        // ------------------------------------------------------------------
        public static void ConfigureFbxBlendShapeNormalsBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string fbxPath = GetArg(args, "-fbxPath", "Assets/GameCharacters/Milltina/Milltina_kisekae.fbx");
                string modeArg = GetArg(args, "-mode", "None");
                string prefabPath = GetArg(args, "-prefabPath", DefaultPrefabPath);

                if (!Enum.TryParse(modeArg, true, out ModelImporterNormals targetMode))
                    throw new ArgumentException("Invalid -mode (expected None|Import|Calculate): " + modeArg);

                var mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                if (mi == null)
                    throw new FileNotFoundException("ModelImporter not found for FBX: " + fbxPath);

                ModelImporterNormals prevMode = mi.importBlendShapeNormals;
                mi.importBlendShapeNormals = targetMode;
                mi.SaveAndReimport();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null) throw new FileNotFoundException("Prefab not found: " + prefabPath);
                VerifyMaterialsAndFindFaceSmr(prefab, out SkinnedMeshRenderer faceSmr, out int matsWithTex, out int matsTotal, out int errShaders);
                if (faceSmr == null || faceSmr.sharedMesh == null)
                    throw new InvalidOperationException("Face SMR not found after reimport");

                Mesh mesh = faceSmr.sharedMesh;
                int vCount = mesh.vertexCount;
                Vector3[] dVerts = new Vector3[vCount];
                Vector3[] dNorms = new Vector3[vCount];
                Vector3[] dTangs = new Vector3[vCount];
                Vector3[] baseNorms = mesh.normals;

                int totalNonZeroNormVerts = 0;
                float globalMaxNormAngle = 0f;
                var dispParts = new List<string>();
                foreach (var vm in JapaneseVowelMap)
                {
                    int idx = mesh.GetBlendShapeIndex(vm.blendShape);
                    if (idx < 0) throw new InvalidOperationException($"Missing BlendShape '{vm.blendShape}' after reimport");
                    mesh.GetBlendShapeFrameVertices(idx, mesh.GetBlendShapeFrameCount(idx) - 1, dVerts, dNorms, dTangs);

                    float maxVertMm = 0f;
                    float maxAng = 0f;
                    int nzNorm = 0;
                    for (int i = 0; i < vCount; i++)
                    {
                        float vmm = dVerts[i].magnitude * 1000f;
                        if (vmm > maxVertMm) maxVertMm = vmm;
                        if (dNorms[i].magnitude > 1e-4f)
                        {
                            nzNorm++;
                            if (baseNorms != null && i < baseNorms.Length)
                            {
                                float a = Vector3.Angle(baseNorms[i].normalized, (baseNorms[i] + dNorms[i]).normalized);
                                if (a > maxAng) maxAng = a;
                            }
                        }
                    }
                    totalNonZeroNormVerts += nzNorm;
                    if (maxAng > globalMaxNormAngle) globalMaxNormAngle = maxAng;
                    dispParts.Add($"{vm.blendShape}:{maxVertMm.ToString("F2", CultureInfo.InvariantCulture)}mm(nzNorm={nzNorm},maxAng={maxAng.ToString("F1", CultureInfo.InvariantCulture)}deg)");
                }

                bool pass = mi.importBlendShapeNormals == targetMode
                    && (targetMode != ModelImporterNormals.None || (totalNonZeroNormVerts == 0 && globalMaxNormAngle <= 0.001f))
                    && errShaders == 0
                    && matsWithTex == matsTotal;

                Debug.Log($"LIPSYNC_NORMALS_DIAG: Reimported {fbxPath} importBlendShapeNormals={prevMode}->{mi.importBlendShapeNormals} importNormals={mi.importNormals} MatsWithTex={matsWithTex}/{matsTotal} ErrShaders={errShaders}");
                Debug.Log($"LIPSYNC_NORMALS_DIAG: PostReimportVowels=[{string.Join(", ", dispParts)}]");

                string json = "{"
                    + $"\"pass\":{(pass ? "true" : "false")},"
                    + $"\"fbx\":\"{EscapeJson(fbxPath)}\","
                    + $"\"prev_mode\":\"{prevMode}\",\"new_mode\":\"{mi.importBlendShapeNormals}\","
                    + $"\"import_normals\":\"{mi.importNormals}\","
                    + $"\"total_nonzero_norm_verts\":{totalNonZeroNormVerts},"
                    + $"\"max_norm_angle_deg\":{globalMaxNormAngle.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"mats_with_tex\":{matsWithTex},\"mats_total\":{matsTotal},\"err_shaders\":{errShaders}"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);

                if (!pass)
                    throw new InvalidOperationException("Post-reimport BlendShape normal gate FAILED.");
            }
            catch (Exception ex)
            {
                Debug.LogError("LIPSYNC_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        // ------------------------------------------------------------------
        // 1.5 Profile & CompareMethod Quantitative Benchmark (Fast -nographics)
        // ------------------------------------------------------------------
        public static void CompareProfilesDiagnosticBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string wavAssetPath = GetArg(args, "-wavAsset", DefaultUnityOutFolder + "/sample_20261211_0151_v01.wav");
                AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(wavAssetPath);
                if (clip == null) throw new FileNotFoundException("AudioClip not found: " + wavAssetPath);
                clip.LoadAudioData();

                string[] profilePaths =
                {
                    "Packages/com.hecomi.ulipsync/Assets/Profiles/uLipSync-Profile-Sample-Female.asset",
                    "Packages/com.hecomi.ulipsync/Assets/Profiles/uLipSync-Profile-Sample.asset",
                    "Packages/com.hecomi.ulipsync/Assets/Profiles/uLipSync-Profile-Sample-Male.asset",
                };
                CompareMethod[] methods = { CompareMethod.L1Norm, CompareMethod.L2Norm, CompareMethod.CosineSimilarity };

                foreach (string pp in profilePaths)
                {
                    Profile srcProf = AssetDatabase.LoadAssetAtPath<Profile>(pp);
                    if (srcProf == null) continue;
                    string pName = Path.GetFileNameWithoutExtension(pp);
                    foreach (var cm in methods)
                    {
                        Profile tmpProf = UnityEngine.Object.Instantiate(srcProf);
                        tmpProf.compareMethod = cm;
                        tmpProf.UpdateMeansAndStandardization();

                        BakedData bd = ScriptableObject.CreateInstance<BakedData>();
                        bd.profile = tmpProf;
                        bd.audioClip = clip;
                        InvokeOfficialBakedDataBake(bd);

                        var dom = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        var vowelMaxRatio = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
                        int activeFrames = 0;
                        foreach (var fr in bd.frames)
                        {
                            if (fr.volume < 0.015f) continue; // ~ -1.82 log10
                            activeFrames++;
                            if (fr.phonemes == null || fr.phonemes.Count == 0) continue;
                            var best = fr.phonemes.OrderByDescending(p => p.ratio).First();
                            dom[best.phoneme] = dom.TryGetValue(best.phoneme, out int c) ? c + 1 : 1;
                            foreach (var ph in fr.phonemes)
                            {
                                if (!vowelMaxRatio.TryGetValue(ph.phoneme, out float cur) || ph.ratio > cur)
                                    vowelMaxRatio[ph.phoneme] = ph.ratio;
                            }
                        }
                        int vowelTypes = new[] { "A", "I", "U", "E", "O" }.Count(v => dom.TryGetValue(v, out int c) && c >= 3);
                        string domStr = string.Join(", ", dom.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key}:{kv.Value}"));
                        Debug.Log($"LIPSYNC_COMPARE: {pName} | {cm} | active={activeFrames}/{bd.frames.Count} | vowelTypes={vowelTypes}/5 | dom=[{domStr}]");

                        UnityEngine.Object.DestroyImmediate(bd);
                        UnityEngine.Object.DestroyImmediate(tmpProf);
                    }
                }
                Debug.Log("RESULT_JSON:{\"compare_done\":true}");
            }
            catch (Exception ex)
            {
                Debug.LogError("LIPSYNC_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        // ------------------------------------------------------------------
        // 2. Workflow B Step 1: Prepare, Bake & Verify-First Diagnostics
        // ------------------------------------------------------------------
        public static void BakeAudioToLipsyncBatch()
        {
            GameObject tempInstance = null;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));

                string audioSourceArg = GetArg(args, "-audioSource", "");
                string audioSourceAbs = ResolveAudioSource(projectRoot, audioSourceArg);
                string sourceFileName = Path.GetFileName(audioSourceAbs);

                string clipId = GetArg(args, "-clipId", "");
                if (string.IsNullOrWhiteSpace(clipId))
                    clipId = SanitizeAsciiId(Path.GetFileNameWithoutExtension(audioSourceAbs)) + "_v01";

                string profilePath = GetArg(args, "-profilePath", DefaultProfilePath);
                string compareMethodArg = GetArg(args, "-compareMethod", "");
                string prefabPath = GetArg(args, "-prefabPath", DefaultPrefabPath);
                string unityOutFolder = GetArg(args, "-unityOutFolder", DefaultUnityOutFolder).TrimEnd('/');
                string readyOutRoot = GetArg(args, "-readyOutFolder", "assets_ready/lipsync");
                string normalizePeakArg = GetArg(args, "-normalizePeakDb", "-6.0");
                float sampleFps = ParseFloat(GetArg(args, "-sampleFps", "30.0"), 30f);
                float keyThreshold = ParseFloat(GetArg(args, "-threshold", "0.005"), 0.005f);
                float maxBlendShapeValue = ParseFloat(GetArg(args, "-maxBlendShapeValue", "100.0"), 100f);
                float smoothness = ParseFloat(GetArg(args, "-smoothness", "0.05"), 0.05f);
                string minVolArg = GetArg(args, "-minVolume", "auto");
                string maxVolArg = GetArg(args, "-maxVolume", "auto");
                float volumeScale = ParseFloat(GetArg(args, "-volumeScale", "1.0"), 1.0f);

                // Gate 1: Verify prefab materials & Japanese vowel BlendShapes
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null)
                    throw new FileNotFoundException("Prefab not found: " + prefabPath);

                VerifyMaterialsAndFindFaceSmr(prefab, out SkinnedMeshRenderer prefabFaceSmr, out int matsWithTex, out int matsTotal, out int errShaders);
                if (errShaders > 0 || matsWithTex < matsTotal)
                    throw new InvalidOperationException($"Material/Texture gate failed: MatsWithTex={matsWithTex}/{matsTotal} ErrShaders={errShaders}");
                if (prefabFaceSmr == null || prefabFaceSmr.sharedMesh == null)
                    throw new InvalidOperationException("Face SkinnedMeshRenderer not found on prefab: " + prefabPath);

                foreach (var vm in JapaneseVowelMap)
                {
                    int bsIdx = prefabFaceSmr.sharedMesh.GetBlendShapeIndex(vm.blendShape);
                    if (bsIdx < 0)
                        throw new InvalidOperationException($"Missing Japanese vowel BlendShape '{vm.blendShape}' on {prefabFaceSmr.name}");
                }

                // Gate 2: Load uLipSync Profile (clone into project folder if overriding CompareMethod)
                Profile srcProfile = AssetDatabase.LoadAssetAtPath<Profile>(profilePath);
                if (srcProfile == null)
                    throw new FileNotFoundException("uLipSync Profile not found: " + profilePath);
                Profile profile = srcProfile;
                EnsureAssetFolder(unityOutFolder);
                if (!string.IsNullOrWhiteSpace(compareMethodArg) && Enum.TryParse(compareMethodArg, true, out CompareMethod overrideCm) && srcProfile.compareMethod != overrideCm)
                {
                    string customProfilePath = $"{unityOutFolder}/{clipId}_Profile.asset";
                    if (AssetDatabase.LoadAssetAtPath<Profile>(customProfilePath) != null)
                        AssetDatabase.DeleteAsset(customProfilePath);
                    profile = UnityEngine.Object.Instantiate(srcProfile);
                    profile.compareMethod = overrideCm;
                    profile.UpdateMeansAndStandardization();
                    AssetDatabase.CreateAsset(profile, customProfilePath);
                    AssetDatabase.SaveAssets();
                    profilePath = customProfilePath;
                }
                string[] profilePhonemes = profile.GetPhonemeNames();
                Debug.Log($"LIPSYNC_BAKE_DIAG: Profile={profilePath} Phonemes=[{string.Join(",", profilePhonemes)}] TargetSampleRate={profile.targetSampleRate} Compare={profile.compareMethod}");

                // Step A: Convert source MP3/WAV to 44100 Hz mono 16-bit PCM WAV (with optional peak normalization)
                string wavAssetPath = $"{unityOutFolder}/{clipId}.wav";
                string wavAbsPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", wavAssetPath));
                ConvertAndNormalizeAudio(audioSourceAbs, wavAbsPath, normalizePeakArg, out float origMeanDb, out float origPeakDb, out float appliedGainDb, out float outPeakDb);

                AssetDatabase.ImportAsset(wavAssetPath, ImportAssetOptions.ForceUpdate);
                var audioImporter = AssetImporter.GetAtPath(wavAssetPath) as AudioImporter;
                if (audioImporter != null)
                {
                    var settings = audioImporter.defaultSampleSettings;
                    settings.loadType = AudioClipLoadType.DecompressOnLoad;
                    settings.compressionFormat = AudioCompressionFormat.PCM;
                    settings.preloadAudioData = true;
                    audioImporter.defaultSampleSettings = settings;
                    audioImporter.forceToMono = true;
                    audioImporter.SaveAndReimport();
                }

                AudioClip audioClip = AssetDatabase.LoadAssetAtPath<AudioClip>(wavAssetPath);
                if (audioClip == null)
                    throw new InvalidOperationException("Failed to import AudioClip: " + wavAssetPath);
                audioClip.LoadAudioData();
                Debug.Log($"LIPSYNC_BAKE_DIAG: Audio={sourceFileName} ClipLen={audioClip.length.ToString("F3", CultureInfo.InvariantCulture)}s Freq={audioClip.frequency}Hz Ch={audioClip.channels} Samples={audioClip.samples} OrigPeak={origPeakDb.ToString("F1", CultureInfo.InvariantCulture)}dB Gain=+{appliedGainDb.ToString("F1", CultureInfo.InvariantCulture)}dB OutPeak={outPeakDb.ToString("F1", CultureInfo.InvariantCulture)}dB");

                // Step B: Create and bake uLipSync.BakedData using official BakedDataEditor.Bake()
                string bakedAssetPath = $"{unityOutFolder}/{clipId}_BakedData.asset";
                BakedData bakedData = AssetDatabase.LoadAssetAtPath<BakedData>(bakedAssetPath);
                if (bakedData == null)
                {
                    bakedData = ScriptableObject.CreateInstance<BakedData>();
                    AssetDatabase.CreateAsset(bakedData, bakedAssetPath);
                }
                bakedData.profile = profile;
                bakedData.audioClip = audioClip;
                EditorUtility.SetDirty(bakedData);
                AssetDatabase.SaveAssets();

                InvokeOfficialBakedDataBake(bakedData);
                EditorUtility.SetDirty(bakedData);
                AssetDatabase.SaveAssets();

                if (bakedData.frames == null || bakedData.frames.Count == 0)
                    throw new InvalidOperationException("BakedData has 0 frames after Bake().");

                // Analyze BakedData frame volume & phoneme distribution
                var vols = new List<float>(bakedData.frames.Count);
                var logVols = new List<float>(bakedData.frames.Count);
                var dominantCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var fr in bakedData.frames)
                {
                    vols.Add(fr.volume);
                    if (fr.volume > 1e-6f)
                        logVols.Add(Mathf.Log10(fr.volume));
                    if (fr.phonemes != null && fr.phonemes.Count > 0)
                    {
                        var best = fr.phonemes.OrderByDescending(p => p.ratio).First();
                        string key = best.phoneme ?? "?";
                        dominantCounts[key] = dominantCounts.TryGetValue(key, out int c) ? c + 1 : 1;
                    }
                }
                vols.Sort();
                logVols.Sort();
                float maxLinVol = vols[vols.Count - 1];
                float p95LogVol = logVols.Count > 0 ? logVols[Mathf.Clamp((int)(logVols.Count * 0.95f), 0, logVols.Count - 1)] : -1.5f;
                float p50LogVol = logVols.Count > 0 ? logVols[Mathf.Clamp((int)(logVols.Count * 0.50f), 0, logVols.Count - 1)] : -2.5f;
                float p15LogVol = logVols.Count > 0 ? logVols[Mathf.Clamp((int)(logVols.Count * 0.15f), 0, logVols.Count - 1)] : -3.5f;

                float minVol = string.Equals(minVolArg, "auto", StringComparison.OrdinalIgnoreCase)
                    ? Mathf.Clamp(p95LogVol - 1.35f, -3.5f, -1.8f)
                    : ParseFloat(minVolArg, -2.5f);
                float maxVol = string.Equals(maxVolArg, "auto", StringComparison.OrdinalIgnoreCase)
                    ? Mathf.Clamp(p95LogVol + 0.05f, minVol + 0.6f, -0.3f)
                    : ParseFloat(maxVolArg, -1.5f);

                string domSummary = string.Join(", ", dominantCounts.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key}:{kv.Value}"));
                Debug.Log($"LIPSYNC_BAKE_DIAG: BakedFrames={bakedData.frames.Count} Dur={bakedData.duration.ToString("F3", CultureInfo.InvariantCulture)}s MaxLinVol={maxLinVol.ToString("F4", CultureInfo.InvariantCulture)} LogVol(p15/p50/p95)={p15LogVol.ToString("F2", CultureInfo.InvariantCulture)}/{p50LogVol.ToString("F2", CultureInfo.InvariantCulture)}/{p95LogVol.ToString("F2", CultureInfo.InvariantCulture)} AutoRange=[{minVol.ToString("F2", CultureInfo.InvariantCulture)}..{maxVol.ToString("F2", CultureInfo.InvariantCulture)}]");
                Debug.Log($"LIPSYNC_BAKE_DIAG: DominantPhonemes=[{domSummary}]");

                // Step C: Measure static Japanese vowel BlendShape mesh displacement on temporary prefab instance
                tempInstance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                tempInstance.transform.position = Vector3.zero;
                tempInstance.transform.rotation = Quaternion.identity;
                VerifyMaterialsAndFindFaceSmr(tempInstance, out SkinnedMeshRenderer faceSmr, out _, out _, out _);

                var vowelDispMm = MeasureVowelBlendShapeDisplacementsMm(faceSmr);
                string dispSummary = string.Join(", ", vowelDispMm.Select(kv => $"{kv.Key}:{kv.Value.ToString("F1", CultureInfo.InvariantCulture)}mm"));
                Debug.Log($"LIPSYNC_BAKE_DIAG: VowelMeshDisp@100=[{dispSummary}]");

                // Step D: Bake standard Unity AnimationClip via official uLipSync.AnimationUtil
                var bsComp = tempInstance.AddComponent<uLipSyncBlendShape>();
                bsComp.updateMethod = UpdateMethod.External;
                bsComp.skinnedMeshRenderer = faceSmr;
                bsComp.maxBlendShapeValue = maxBlendShapeValue * volumeScale;
                bsComp.minVolume = minVol;
                bsComp.maxVolume = maxVol;
                bsComp.smoothness = smoothness;
                bsComp.usePhonemeBlend = true;
                bsComp.blendShapes = new List<uLipSyncBlendShape.BlendShapeInfo>();

                foreach (var vm in JapaneseVowelMap)
                {
                    string matchedPhoneme = profilePhonemes.FirstOrDefault(p => string.Equals(p, vm.phoneme, StringComparison.OrdinalIgnoreCase)) ?? vm.phoneme;
                    var info = bsComp.AddBlendShape(matchedPhoneme, vm.blendShape);
                    info.maxWeight = 1.0f;
                }

                var animInput = new CreateAnimationClipFromBakedDataInput
                {
                    gameObject = tempInstance,
                    animBake = bsComp,
                    sampleFrameRate = sampleFps,
                    threshold = keyThreshold,
                    bakedData = bakedData,
                };
                AnimationClip animClip = AnimationUtil.CreateAnimationClipFromBakedData(animInput);
                if (animClip == null)
                    throw new InvalidOperationException("AnimationUtil.CreateAnimationClipFromBakedData returned null.");

                string animAssetPath = $"{unityOutFolder}/{clipId}.anim";
                if (AssetDatabase.LoadAssetAtPath<AnimationClip>(animAssetPath) != null)
                    AssetDatabase.DeleteAsset(animAssetPath);
                AssetDatabase.CreateAsset(animClip, animAssetPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                // Step E: Quantitative verification of baked AnimationClip playback & animated mouth vertex motion
                var curveBindings = AnimationUtility.GetCurveBindings(animClip);
                var diag = VerifyBakedClipPlayback(tempInstance, faceSmr, animClip, sampleFps);
                Debug.Log($"LIPSYNC_BAKE_DIAG: AnimClip={animAssetPath} Curves={curveBindings.Length} Dur={animClip.length.ToString("F3", CultureInfo.InvariantCulture)}s ActiveFrames={diag.activeFrames}/{diag.totalFrames} ({diag.activePct.ToString("F1", CultureInfo.InvariantCulture)}%) DistinctVowels={diag.distinctVowels}/5 MaxMouthDisp={diag.maxMouthDispMm.ToString("F2", CultureInfo.InvariantCulture)}mm MeanActiveDisp={diag.meanActiveDispMm.ToString("F2", CultureInfo.InvariantCulture)}mm MeanStepDelta={diag.meanStepDelta.ToString("F2", CultureInfo.InvariantCulture)}");
                Debug.Log($"LIPSYNC_BAKE_DIAG: PerVowelMax=[{diag.perVowelSummary}]");

                bool diagPass = curveBindings.Length >= 5
                    && diag.activeFrames > 0
                    && diag.distinctVowels >= 3
                    && diag.maxMouthDispMm >= 2.0f
                    && errShaders == 0
                    && matsWithTex == matsTotal;

                // Step F: Export portable artifacts into assets_ready/lipsync/<clipId>/
                string readyDirAbs = Path.GetFullPath(Path.Combine(projectRoot, readyOutRoot, clipId));
                Directory.CreateDirectory(readyDirAbs);

                string animAbsSrc = Path.GetFullPath(Path.Combine(Application.dataPath, "..", animAssetPath));
                string bakedAbsSrc = Path.GetFullPath(Path.Combine(Application.dataPath, "..", bakedAssetPath));
                File.Copy(animAbsSrc, Path.Combine(readyDirAbs, clipId + ".anim"), true);
                File.Copy(bakedAbsSrc, Path.Combine(readyDirAbs, clipId + "_BakedData.asset"), true);
                File.Copy(wavAbsPath, Path.Combine(readyDirAbs, clipId + ".wav"), true);
                string profileJsonPath = Path.Combine(readyDirAbs, clipId + "_profile.json");
                profile.Export(profileJsonPath);

                string relReadyDir = Path.Combine(readyOutRoot, clipId).Replace('\\', '/');
                string json = "{"
                    + $"\"pass\":{(diagPass ? "true" : "false")},"
                    + $"\"clip_id\":\"{EscapeJson(clipId)}\","
                    + $"\"source_audio\":\"{EscapeJson(sourceFileName)}\","
                    + $"\"wav_asset\":\"{EscapeJson(wavAssetPath)}\","
                    + $"\"baked_data_asset\":\"{EscapeJson(bakedAssetPath)}\","
                    + $"\"anim_clip_asset\":\"{EscapeJson(animAssetPath)}\","
                    + $"\"ready_dir\":\"{EscapeJson(relReadyDir)}\","
                    + $"\"duration_sec\":{animClip.length.ToString("F3", CultureInfo.InvariantCulture)},"
                    + $"\"fps\":{sampleFps.ToString("F1", CultureInfo.InvariantCulture)},"
                    + $"\"baked_frames\":{bakedData.frames.Count},"
                    + $"\"curves\":{curveBindings.Length},"
                    + $"\"mats_with_tex\":{matsWithTex},\"mats_total\":{matsTotal},\"err_shaders\":{errShaders},"
                    + $"\"orig_peak_db\":{origPeakDb.ToString("F1", CultureInfo.InvariantCulture)},"
                    + $"\"applied_gain_db\":{appliedGainDb.ToString("F1", CultureInfo.InvariantCulture)},"
                    + $"\"min_volume\":{minVol.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"max_volume\":{maxVol.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"active_frames\":{diag.activeFrames},\"total_frames\":{diag.totalFrames},"
                    + $"\"distinct_vowels\":{diag.distinctVowels},"
                    + $"\"max_mouth_disp_mm\":{diag.maxMouthDispMm.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"mean_active_disp_mm\":{diag.meanActiveDispMm.ToString("F2", CultureInfo.InvariantCulture)}"
                    + "}";

                File.WriteAllText(Path.Combine(readyDirAbs, clipId + "_report.json"), json + Environment.NewLine, Encoding.UTF8);
                Debug.Log("RESULT_JSON:" + json);

                if (!diagPass)
                    throw new InvalidOperationException("Lipsync diagnostic gate FAILED (see LIPSYNC_BAKE_DIAG).");
            }
            catch (Exception ex)
            {
                Debug.LogError("LIPSYNC_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
            finally
            {
                if (tempInstance != null)
                    UnityEngine.Object.DestroyImmediate(tempInstance);
            }
        }

        // ------------------------------------------------------------------
        // 2.5 Workflow B Step 1 Batch: Bake Entire Folder (with prefix exclusion)
        // ------------------------------------------------------------------
        public static void BakeAudioFolderToLipsyncBatch()
        {
            GameObject tempInstance = null;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));

                string audioFolderArg = GetArg(args, "-audioFolder", "assets_raw/audio_jp");
                string includePrefix = GetArg(args, "-includePrefix", "");
                string excludePrefix = GetArg(args, "-excludePrefix", string.IsNullOrEmpty(includePrefix) ? "n_" : "");
                string summaryFileName = GetArg(args, "-summaryFile", "batch_lipsync_summary_v01.json");
                string profilePath = GetArg(args, "-profilePath", DefaultProfilePath);
                string profileOutPath = GetArg(args, "-profileOutPath", "Assets/GameCharacters/Common/Lipsync/Milltina_uLipSync_Profile_L2Norm.asset");
                string compareMethodArg = GetArg(args, "-compareMethod", "L2Norm");
                string prefabPath = GetArg(args, "-prefabPath", DefaultPrefabPath);
                string unityOutFolder = GetArg(args, "-unityOutFolder", "Assets/GameCharacters/Common/Lipsync/Voices").TrimEnd('/');
                string readyOutRoot = GetArg(args, "-readyOutFolder", "assets_ready/lipsync");
                string normalizePeakArg = GetArg(args, "-normalizePeakDb", "-6.0");
                float sampleFps = ParseFloat(GetArg(args, "-sampleFps", "30.0"), 30f);
                float keyThreshold = ParseFloat(GetArg(args, "-threshold", "0.005"), 0.005f);
                float maxBlendShapeValue = ParseFloat(GetArg(args, "-maxBlendShapeValue", "100.0"), 100f);
                float smoothness = ParseFloat(GetArg(args, "-smoothness", "0.045"), 0.045f);
                float minVolOffset = ParseFloat(GetArg(args, "-minVolOffsetFromP95", "1.00"), 1.00f);
                float maxVolOffset = ParseFloat(GetArg(args, "-maxVolOffsetFromP95", "0.03"), 0.03f);

                string audioDirAbs = Path.IsPathRooted(audioFolderArg)
                    ? audioFolderArg
                    : Path.GetFullPath(Path.Combine(projectRoot, audioFolderArg));
                if (!Directory.Exists(audioDirAbs))
                    throw new DirectoryNotFoundException("Audio folder not found: " + audioDirAbs);

                var allFiles = new DirectoryInfo(audioDirAbs)
                    .GetFiles("*.*", SearchOption.AllDirectories)
                    .Where(f => f.Extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase) ||
                                f.Extension.Equals(".wav", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var targetFiles = new List<FileInfo>();
                var skippedFiles = new List<string>();
                foreach (var fi in allFiles)
                {
                    bool excludedByInclude = !string.IsNullOrEmpty(includePrefix) &&
                        !fi.Name.StartsWith(includePrefix, StringComparison.OrdinalIgnoreCase);
                    bool excludedByExclude = !string.IsNullOrEmpty(excludePrefix) &&
                        fi.Name.StartsWith(excludePrefix, StringComparison.OrdinalIgnoreCase);
                    if (excludedByInclude || excludedByExclude)
                    {
                        skippedFiles.Add(fi.Name);
                    }
                    else
                    {
                        targetFiles.Add(fi);
                    }
                }

                if (targetFiles.Count == 0)
                    throw new InvalidOperationException($"No target audio files found in {audioDirAbs} (skipped={skippedFiles.Count}).");

                Debug.Log($"LIPSYNC_BATCH_DIAG: AudioDir={audioFolderArg} Total={allFiles.Count} Targets={targetFiles.Count} Skipped={skippedFiles.Count} include='{includePrefix}' exclude='{excludePrefix}'");

                // Gate 1: Verify prefab materials, Japanese vowel BlendShapes & zero BlendShape normal shift
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null) throw new FileNotFoundException("Prefab not found: " + prefabPath);

                VerifyMaterialsAndFindFaceSmr(prefab, out SkinnedMeshRenderer prefabFaceSmr, out int matsWithTex, out int matsTotal, out int errShaders);
                if (errShaders > 0 || matsWithTex < matsTotal)
                    throw new InvalidOperationException($"Material/Texture gate failed: MatsWithTex={matsWithTex}/{matsTotal} ErrShaders={errShaders}");
                if (prefabFaceSmr == null || prefabFaceSmr.sharedMesh == null)
                    throw new InvalidOperationException("Face SkinnedMeshRenderer not found on prefab: " + prefabPath);

                int nonZeroNormVerts = 0;
                {
                    Mesh m = prefabFaceSmr.sharedMesh;
                    Vector3[] dv = new Vector3[m.vertexCount];
                    Vector3[] dn = new Vector3[m.vertexCount];
                    Vector3[] dt = new Vector3[m.vertexCount];
                    foreach (var vm in JapaneseVowelMap)
                    {
                        int bsIdx = m.GetBlendShapeIndex(vm.blendShape);
                        if (bsIdx < 0) throw new InvalidOperationException($"Missing Japanese vowel BlendShape '{vm.blendShape}'");
                        m.GetBlendShapeFrameVertices(bsIdx, m.GetBlendShapeFrameCount(bsIdx) - 1, dv, dn, dt);
                        for (int i = 0; i < dn.Length; i++) if (dn[i].magnitude > 1e-4f) nonZeroNormVerts++;
                    }
                }
                Debug.Log($"LIPSYNC_BATCH_DIAG: PrefabGate MatsWithTex={matsWithTex}/{matsTotal} ErrShaders={errShaders} VowelNonZeroNormVerts={nonZeroNormVerts}");

                // Gate 2: Prepare single shared uLipSync Profile asset
                EnsureAssetFolder(unityOutFolder);
                string profileFolder = Path.GetDirectoryName(profileOutPath).Replace('\\', '/');
                EnsureAssetFolder(profileFolder);

                Profile sharedProfile = AssetDatabase.LoadAssetAtPath<Profile>(profileOutPath);
                if (sharedProfile == null)
                {
                    Profile srcProfile = AssetDatabase.LoadAssetAtPath<Profile>(profilePath);
                    if (srcProfile == null) throw new FileNotFoundException("uLipSync Profile not found: " + profilePath);
                    sharedProfile = UnityEngine.Object.Instantiate(srcProfile);
                    if (!string.IsNullOrWhiteSpace(compareMethodArg) && Enum.TryParse(compareMethodArg, true, out CompareMethod parsedCm))
                        sharedProfile.compareMethod = parsedCm;
                    sharedProfile.UpdateMeansAndStandardization();
                    AssetDatabase.CreateAsset(sharedProfile, profileOutPath);
                    AssetDatabase.SaveAssets();
                }

                string[] profilePhonemes = sharedProfile.GetPhonemeNames();
                string readyRootAbs = Path.GetFullPath(Path.Combine(projectRoot, readyOutRoot));
                Directory.CreateDirectory(readyRootAbs);
                sharedProfile.Export(Path.Combine(readyRootAbs, Path.GetFileNameWithoutExtension(profileOutPath) + ".json"));

                // Step A: Convert all target MP3/WAV files to PCM WAV first, then refresh AssetDatabase once
                var wavMeta = new List<(FileInfo fi, string clipId, string wavAssetPath, string wavAbsPath, float origPeakDb, float gainDb, float outPeakDb)>();
                foreach (var fi in targetFiles)
                {
                    string clipId = SanitizeAsciiId(Path.GetFileNameWithoutExtension(fi.Name));
                    string wavAssetPath = $"{unityOutFolder}/{clipId}.wav";
                    string wavAbsPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", wavAssetPath));
                    ConvertAndNormalizeAudio(fi.FullName, wavAbsPath, normalizePeakArg, out _, out float origPeakDb, out float gainDb, out float outPeakDb);
                    wavMeta.Add((fi, clipId, wavAssetPath, wavAbsPath, origPeakDb, gainDb, outPeakDb));
                }

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                foreach (var item in wavMeta)
                {
                    var audioImporter = AssetImporter.GetAtPath(item.wavAssetPath) as AudioImporter;
                    if (audioImporter != null)
                    {
                        var s = audioImporter.defaultSampleSettings;
                        s.loadType = AudioClipLoadType.DecompressOnLoad;
                        s.compressionFormat = AudioCompressionFormat.PCM;
                        s.preloadAudioData = true;
                        audioImporter.defaultSampleSettings = s;
                        audioImporter.forceToMono = true;
                        audioImporter.SaveAndReimport();
                    }
                }

                // Instantiate temporary prefab once for all clips
                tempInstance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                tempInstance.transform.position = Vector3.zero;
                tempInstance.transform.rotation = Quaternion.identity;
                VerifyMaterialsAndFindFaceSmr(tempInstance, out SkinnedMeshRenderer faceSmr, out _, out _, out _);

                var bsComp = tempInstance.AddComponent<uLipSyncBlendShape>();
                bsComp.updateMethod = UpdateMethod.External;
                bsComp.skinnedMeshRenderer = faceSmr;
                bsComp.maxBlendShapeValue = maxBlendShapeValue;
                bsComp.smoothness = smoothness;
                bsComp.usePhonemeBlend = true;
                bsComp.blendShapes = new List<uLipSyncBlendShape.BlendShapeInfo>();
                foreach (var vm in JapaneseVowelMap)
                {
                    string matchedPhoneme = profilePhonemes.FirstOrDefault(p => string.Equals(p, vm.phoneme, StringComparison.OrdinalIgnoreCase)) ?? vm.phoneme;
                    var info = bsComp.AddBlendShape(matchedPhoneme, vm.blendShape);
                    info.maxWeight = 1.0f;
                }

                int passedCount = 0;
                int failedCount = 0;
                float totalDurSec = 0f;
                var clipJsons = new List<string>();
                var failedIds = new List<string>();

                foreach (var item in wavMeta)
                {
                    AudioClip audioClip = AssetDatabase.LoadAssetAtPath<AudioClip>(item.wavAssetPath);
                    if (audioClip == null) throw new InvalidOperationException("Failed to load AudioClip: " + item.wavAssetPath);
                    audioClip.LoadAudioData();

                    string bakedAssetPath = $"{unityOutFolder}/{item.clipId}_BakedData.asset";
                    BakedData bakedData = AssetDatabase.LoadAssetAtPath<BakedData>(bakedAssetPath);
                    if (bakedData == null)
                    {
                        bakedData = ScriptableObject.CreateInstance<BakedData>();
                        AssetDatabase.CreateAsset(bakedData, bakedAssetPath);
                    }
                    bakedData.profile = sharedProfile;
                    bakedData.audioClip = audioClip;
                    EditorUtility.SetDirty(bakedData);
                    AssetDatabase.SaveAssets();

                    InvokeOfficialBakedDataBake(bakedData);
                    EditorUtility.SetDirty(bakedData);
                    AssetDatabase.SaveAssets();

                    var logVols = new List<float>(bakedData.frames.Count);
                    foreach (var fr in bakedData.frames)
                        if (fr.volume > 1e-6f) logVols.Add(Mathf.Log10(fr.volume));
                    logVols.Sort();
                    float p95LogVol = logVols.Count > 0 ? logVols[Mathf.Clamp((int)(logVols.Count * 0.95f), 0, logVols.Count - 1)] : -1.0f;
                    float minVol = Mathf.Clamp(p95LogVol - minVolOffset, -2.15f, -1.50f);
                    float maxVol = Mathf.Clamp(p95LogVol + maxVolOffset, minVol + 0.65f, -0.50f);

                    bsComp.minVolume = minVol;
                    bsComp.maxVolume = maxVol;

                    var animInput = new CreateAnimationClipFromBakedDataInput
                    {
                        gameObject = tempInstance,
                        animBake = bsComp,
                        sampleFrameRate = sampleFps,
                        threshold = keyThreshold,
                        bakedData = bakedData,
                    };
                    AnimationClip animClip = AnimationUtil.CreateAnimationClipFromBakedData(animInput);
                    if (animClip == null) throw new InvalidOperationException("CreateAnimationClipFromBakedData returned null for " + item.clipId);

                    string animAssetPath = $"{unityOutFolder}/{item.clipId}.anim";
                    if (AssetDatabase.LoadAssetAtPath<AnimationClip>(animAssetPath) != null)
                        AssetDatabase.DeleteAsset(animAssetPath);
                    AssetDatabase.CreateAsset(animClip, animAssetPath);
                    AssetDatabase.SaveAssets();

                    var bindings = AnimationUtility.GetCurveBindings(animClip);
                    var diag = VerifyBakedClipPlayback(tempInstance, faceSmr, animClip, sampleFps);

                    bool clipPass = bindings.Length >= 5
                        && bakedData.frames.Count > 0
                        && diag.activeFrames > 0
                        && diag.distinctVowels >= 1
                        && diag.maxMouthDispMm >= 2.0f;

                    if (clipPass) passedCount++;
                    else { failedCount++; failedIds.Add(item.clipId); }
                    totalDurSec += animClip.length;

                    // Export portable artifacts into assets_ready/lipsync/<clipId>/
                    string clipReadyDir = Path.Combine(readyRootAbs, item.clipId);
                    Directory.CreateDirectory(clipReadyDir);
                    File.Copy(Path.GetFullPath(Path.Combine(Application.dataPath, "..", animAssetPath)), Path.Combine(clipReadyDir, item.clipId + ".anim"), true);
                    File.Copy(Path.GetFullPath(Path.Combine(Application.dataPath, "..", bakedAssetPath)), Path.Combine(clipReadyDir, item.clipId + "_BakedData.asset"), true);
                    File.Copy(item.wavAbsPath, Path.Combine(clipReadyDir, item.clipId + ".wav"), true);

                    string clipJson = "{"
                        + $"\"clip_id\":\"{EscapeJson(item.clipId)}\","
                        + $"\"source\":\"{EscapeJson(item.fi.Name)}\","
                        + $"\"pass\":{(clipPass ? "true" : "false")},"
                        + $"\"duration_sec\":{animClip.length.ToString("F3", CultureInfo.InvariantCulture)},"
                        + $"\"baked_frames\":{bakedData.frames.Count},"
                        + $"\"curves\":{bindings.Length},"
                        + $"\"orig_peak_db\":{item.origPeakDb.ToString("F1", CultureInfo.InvariantCulture)},"
                        + $"\"gain_db\":{item.gainDb.ToString("F1", CultureInfo.InvariantCulture)},"
                        + $"\"min_vol\":{minVol.ToString("F2", CultureInfo.InvariantCulture)},"
                        + $"\"max_vol\":{maxVol.ToString("F2", CultureInfo.InvariantCulture)},"
                        + $"\"active_frames\":{diag.activeFrames},\"total_frames\":{diag.totalFrames},"
                        + $"\"active_pct\":{diag.activePct.ToString("F1", CultureInfo.InvariantCulture)},"
                        + $"\"distinct_vowels\":{diag.distinctVowels},"
                        + $"\"max_mouth_disp_mm\":{diag.maxMouthDispMm.ToString("F2", CultureInfo.InvariantCulture)},"
                        + $"\"mean_active_disp_mm\":{diag.meanActiveDispMm.ToString("F2", CultureInfo.InvariantCulture)},"
                        + $"\"per_vowel\":\"{EscapeJson(diag.perVowelSummary)}\""
                        + "}";
                    File.WriteAllText(Path.Combine(clipReadyDir, item.clipId + "_report.json"), clipJson + Environment.NewLine, Encoding.UTF8);
                    clipJsons.Add(clipJson);

                    Debug.Log($"LIPSYNC_BATCH_CLIP: {(clipPass ? "PASS" : "FAIL")} | {item.clipId} | dur={animClip.length.ToString("F2", CultureInfo.InvariantCulture)}s | gain=+{item.gainDb.ToString("F1", CultureInfo.InvariantCulture)}dB | vol=[{minVol.ToString("F2", CultureInfo.InvariantCulture)}..{maxVol.ToString("F2", CultureInfo.InvariantCulture)}] | active={diag.activeFrames}/{diag.totalFrames}({diag.activePct.ToString("F0", CultureInfo.InvariantCulture)}%) | vowels={diag.distinctVowels}/5 | maxDisp={diag.maxMouthDispMm.ToString("F2", CultureInfo.InvariantCulture)}mm | [{diag.perVowelSummary}]");
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                bool allPass = failedCount == 0 && nonZeroNormVerts == 0 && errShaders == 0 && matsWithTex == matsTotal;
                string summaryJson = "{"
                    + $"\"pass\":{(allPass ? "true" : "false")},"
                    + $"\"audio_folder\":\"{EscapeJson(audioFolderArg)}\","
                    + $"\"exclude_prefix\":\"{EscapeJson(excludePrefix)}\","
                    + $"\"unity_out_folder\":\"{EscapeJson(unityOutFolder)}\","
                    + $"\"profile_asset\":\"{EscapeJson(profileOutPath)}\","
                    + $"\"ready_out_folder\":\"{EscapeJson(readyOutRoot)}\","
                    + $"\"total_found\":{allFiles.Count},"
                    + $"\"target_count\":{targetFiles.Count},"
                    + $"\"skipped_count\":{skippedFiles.Count},"
                    + $"\"passed_count\":{passedCount},"
                    + $"\"failed_count\":{failedCount},"
                    + $"\"total_duration_sec\":{totalDurSec.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"mats_with_tex\":{matsWithTex},\"mats_total\":{matsTotal},\"err_shaders\":{errShaders},"
                    + $"\"vowel_nonzero_norm_verts\":{nonZeroNormVerts},"
                    + $"\"skipped_files\":[{string.Join(",", skippedFiles.Select(s => "\"" + EscapeJson(s) + "\""))}],"
                    + $"\"clips\":[{string.Join(",", clipJsons)}]"
                    + "}";
                File.WriteAllText(Path.Combine(readyRootAbs, summaryFileName), summaryJson + Environment.NewLine, Encoding.UTF8);

                string compactJson = "{"
                    + $"\"pass\":{(allPass ? "true" : "false")},"
                    + $"\"target_count\":{targetFiles.Count},\"skipped_count\":{skippedFiles.Count},"
                    + $"\"passed_count\":{passedCount},\"failed_count\":{failedCount},"
                    + $"\"total_duration_sec\":{totalDurSec.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"unity_out_folder\":\"{EscapeJson(unityOutFolder)}\","
                    + $"\"profile_asset\":\"{EscapeJson(profileOutPath)}\","
                    + $"\"summary_json\":\"{EscapeJson(readyOutRoot.TrimEnd('/') + "/" + summaryFileName)}\","
                    + $"\"mats_with_tex\":{matsWithTex},\"mats_total\":{matsTotal},\"err_shaders\":{errShaders},"
                    + $"\"vowel_nonzero_norm_verts\":{nonZeroNormVerts}"
                    + "}";
                Debug.Log("RESULT_JSON:" + compactJson);

                if (!allPass)
                    throw new InvalidOperationException($"Batch lipsync failed: failedCount={failedCount} [{string.Join(",", failedIds)}], nonZeroNormVerts={nonZeroNormVerts}");
            }
            catch (Exception ex)
            {
                Debug.LogError("LIPSYNC_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
            finally
            {
                if (tempInstance != null)
                    UnityEngine.Object.DestroyImmediate(tempInstance);
            }
        }

        // ------------------------------------------------------------------
        // 3. Face Close-Up 2x1 (Front + 3/4) Preview MP4 Recorder with Audio
        // ------------------------------------------------------------------
        public static void RecordLipsyncPreviewBatch()
        {
            string tempFramesDir = "";
            GameObject camGo = null;
            RenderTexture rt = null;
            Texture2D tileTex = null;
            Texture2D composedTex = null;
            List<(Material mat, Shader origSh, int origQ)> swappedMats = null;
            var origForceRecalc = new List<(SkinnedMeshRenderer smr, bool force, bool offscreen)>();

            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));

                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string animClipPath = GetArg(args, "-animClip", "");
                string wavPathArg = GetArg(args, "-wavPath", "");
                string outputMp4Arg = GetArg(args, "-outputMp4", "work_unity/previews/lipsync_preview_v01.mp4");
                string titleText = GetArg(args, "-title", "Workflow B Step 1 - uLipSync (JP Vowels)");
                int fps = int.Parse(GetArg(args, "-fps", "30"), CultureInfo.InvariantCulture);
                int tileW = int.Parse(GetArg(args, "-tileW", "512"), CultureInfo.InvariantCulture);
                int tileH = int.Parse(GetArg(args, "-tileH", "540"), CultureInfo.InvariantCulture);
                int topPad = 40;
                float sideAzDeg = ParseFloat(GetArg(args, "-sideAzDeg", "26.0"), 26f);
                float camFov = ParseFloat(GetArg(args, "-fov", "26.0"), 26f);
                float camDist = ParseFloat(GetArg(args, "-camDist", "0.52"), 0.52f);
                float focusYOffset = ParseFloat(GetArg(args, "-focusYOffset", "0.025"), 0.025f);

                if (string.IsNullOrWhiteSpace(animClipPath))
                    throw new ArgumentException("Missing required argument: -animClip <Assets/...anim>");
                if (!File.Exists(DefaultFfmpegPath))
                    throw new FileNotFoundException("ffmpeg not found: " + DefaultFfmpegPath);

                AnimationClip animClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(animClipPath);
                if (animClip == null)
                    throw new FileNotFoundException("AnimationClip not found: " + animClipPath);

                string wavAbs = "";
                if (!string.IsNullOrWhiteSpace(wavPathArg))
                {
                    wavAbs = Path.IsPathRooted(wavPathArg)
                        ? wavPathArg
                        : Path.GetFullPath(Path.Combine(projectRoot, wavPathArg));
                    if (!File.Exists(wavAbs))
                    {
                        string unityWavAbs = Path.GetFullPath(Path.Combine(Application.dataPath, "..", wavPathArg));
                        if (File.Exists(unityWavAbs)) wavAbs = unityWavAbs;
                        else throw new FileNotFoundException("Audio WAV not found: " + wavPathArg);
                    }
                }

                string outputMp4Abs = Path.IsPathRooted(outputMp4Arg)
                    ? outputMp4Arg
                    : Path.GetFullPath(Path.Combine(projectRoot, outputMp4Arg));
                Directory.CreateDirectory(Path.GetDirectoryName(outputMp4Abs));

                // Open test scene (lighting + URP + Milltina variant 0)
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

                // Activate primary Milltina variant cleanly via harness if present
                GameObject targetRoot = null;
                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (harness != null)
                {
                    harness.PrepareDeterministicDemo();
                    harness.SelectVariant(0);
                    if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                    if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                    if (harness.variantInstances != null && harness.variantInstances.Length > 0)
                        targetRoot = harness.variantInstances[0];
                }
                if (targetRoot == null)
                    targetRoot = FindPrimaryCharacterInScene();
                if (targetRoot == null)
                    throw new InvalidOperationException("No Milltina character found in scene: " + scenePath);

                // Keep upright rest pose cleanly frozen so only baked lipsync curves drive face BlendShapes
                foreach (var anim in targetRoot.GetComponentsInChildren<Animator>(true))
                    anim.enabled = false;
                foreach (var mb in targetRoot.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null) continue;
                    string tn = mb.GetType().Name;
                    if (tn.Contains("Controller") || tn.Contains("Harness") || tn.Contains("Rig") || tn.Contains("Bridge"))
                        mb.enabled = false;
                }

                var smrs = targetRoot.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                VerifyMaterialsAndFindFaceSmr(targetRoot, out SkinnedMeshRenderer faceSmr, out int matsWithTex, out int matsTotal, out int errShaders);
                if (errShaders > 0 || matsWithTex < matsTotal)
                    throw new InvalidOperationException($"Material/Texture gate failed: MatsWithTex={matsWithTex}/{matsTotal} ErrShaders={errShaders}");

                // RTX 50-series TDR guard + forced skinning recalculation guard
                swappedMats = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(smrs);
                foreach (var smr in smrs)
                {
                    origForceRecalc.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                }

                // Locate Head bone for crisp close-up framing
                Transform headBone = FindHeadBone(targetRoot);
                if (headBone == null)
                    throw new InvalidOperationException("Head bone not found on " + targetRoot.name);

                Vector3 faceFocus = headBone.position + Vector3.up * focusYOffset;
                Vector3 charForward = targetRoot.transform.forward;
                Vector3 charRight = targetRoot.transform.right;

                // Setup capture camera
                camGo = new GameObject("LipsyncPreviewCamera");
                var cam = camGo.AddComponent<Camera>();
                cam.fieldOfView = camFov;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 20f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.17f, 0.21f, 1f);

                rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32);
                rt.antiAliasing = 2;
                rt.Create();
                cam.targetTexture = rt;
                tileTex = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);

                // Progressive GPU warm-up per SMR
                PositionCamera(cam, faceFocus, charForward, charRight, 0f, 3f, camDist);
                foreach (var smr in smrs) smr.enabled = false;
                foreach (var smr in smrs)
                {
                    smr.enabled = true;
                    cam.Render();
                    RenderTexture.active = rt;
                    tileTex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                    RenderTexture.active = null;
                    GL.Flush();
                }

                // Resolve vowel BlendShape indices & curves directly from baked AnimationClip
                int[] vowelIndices = new int[JapaneseVowelMap.Length];
                AnimationCurve[] vowelCurves = ExtractVowelCurves(animClip, faceSmr, vowelIndices);

                int outW = tileW * 2;
                int outH = tileH + topPad;
                composedTex = new Texture2D(outW, outH, TextureFormat.RGB24, false);
                Color32 bgHeader = new Color32(24, 26, 34, 255);
                Color32[] headerFill = Enumerable.Repeat(bgHeader, outW * topPad).ToArray();
                Color32[] vowelColors =
                {
                    new Color32(255, 96, 96, 255),   // A (あ)
                    new Color32(255, 200, 72, 255),  // I (い)
                    new Color32(88, 208, 136, 255),  // U (う)
                    new Color32(88, 176, 255, 255),  // E (え)
                    new Color32(204, 120, 255, 255), // O (お)
                };

                tempFramesDir = Path.Combine(projectRoot, "work_unity", "tmp_lipsync_frames_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                Directory.CreateDirectory(tempFramesDir);

                float dur = Mathf.Max(0.5f, animClip.length);
                int totalFrames = Mathf.Max(1, Mathf.CeilToInt(dur * fps));
                int outOfFrameFrames = 0;

                for (int f = 0; f < totalFrames; f++)
                {
                    float t = Mathf.Min(dur, (float)f / fps);
                    for (int v = 0; v < vowelIndices.Length; v++)
                    {
                        if (vowelIndices[v] >= 0)
                        {
                            float w = vowelCurves[v] != null ? Mathf.Clamp(vowelCurves[v].Evaluate(t), 0f, 100f) : 0f;
                            faceSmr.SetBlendShapeWeight(vowelIndices[v], w);
                        }
                    }

                    // Left tile: Front close-up
                    PositionCamera(cam, faceFocus, charForward, charRight, 0f, 3f, camDist);
                    cam.Render();
                    RenderTexture.active = rt;
                    tileTex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                    RenderTexture.active = null;
                    Color32[] leftPx = tileTex.GetPixels32();

                    // Framing check (head & mouth center inside viewport [0.1..0.9])
                    Vector3 vpFront = cam.WorldToViewportPoint(faceFocus);
                    if (vpFront.z <= 0f || vpFront.x < 0.1f || vpFront.x > 0.9f || vpFront.y < 0.1f || vpFront.y > 0.9f)
                        outOfFrameFrames++;

                    // Right tile: 3/4 view close-up
                    PositionCamera(cam, faceFocus, charForward, charRight, sideAzDeg, 4f, camDist);
                    cam.Render();
                    RenderTexture.active = rt;
                    tileTex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                    RenderTexture.active = null;
                    Color32[] rightPx = tileTex.GetPixels32();

                    // Compose 2x1 image (Unity texture y=0 is bottom, so tiles sit at y=[0..tileH-1], header at y=[tileH..outH-1])
                    composedTex.SetPixels32(0, 0, tileW, tileH, leftPx);
                    composedTex.SetPixels32(tileW, 0, tileW, tileH, rightPx);
                    composedTex.SetPixels32(0, tileH, outW, topPad, headerFill);

                    // Draw live vowel activation bars along the right side of the top header
                    int barBaseX = outW - 260;
                    int barY = tileH + 10;
                    int barH = 20;
                    int barSlotW = 46;
                    for (int v = 0; v < vowelIndices.Length; v++)
                    {
                        float w01 = vowelIndices[v] >= 0 ? Mathf.Clamp01(faceSmr.GetBlendShapeWeight(vowelIndices[v]) / 100f) : 0f;
                        int bx = barBaseX + v * (barSlotW + 4);
                        FillRect(composedTex, bx, barY, barSlotW, barH, new Color32(48, 52, 66, 255));
                        int fillW = Mathf.RoundToInt(w01 * (barSlotW - 4));
                        if (fillW > 0)
                            FillRect(composedTex, bx + 2, barY + 2, fillW, barH - 4, vowelColors[v]);
                    }

                    composedTex.Apply(false, false);
                    byte[] png = composedTex.EncodeToPNG();
                    File.WriteAllBytes(Path.Combine(tempFramesDir, $"frame_{f:D05}.png"), png);
                }

                // Encode PNG sequence + header text + audio into H.264 MP4 via ffmpeg
                string fontPath = @"C\:/Windows/Fonts/arial.ttf";
                string safeTitle = EscapeDrawtext(titleText);
                string vf = $"drawtext=fontfile='{fontPath}':text='{safeTitle}  [Bars\\: A I U E O]':fontcolor=white:fontsize=16:x=14:y=11,"
                    + $"drawbox=x=0:y={topPad}:w={tileW}:h=26:color=black@0.55:t=fill,"
                    + $"drawtext=fontfile='{fontPath}':text='Front Close-Up':fontcolor=white:fontsize=15:x=12:y={topPad + 5},"
                    + $"drawbox=x={tileW}:y={topPad}:w={tileW}:h=26:color=black@0.55:t=fill,"
                    + $"drawtext=fontfile='{fontPath}':text='3/4 View ({sideAzDeg.ToString("F0", CultureInfo.InvariantCulture)} deg)':fontcolor=white:fontsize=15:x={tileW + 12}:y={topPad + 5},"
                    + $"drawbox=x={tileW}:y={topPad}:w=2:h={tileH}:color=white@0.35:t=fill";

                string inputPattern = Path.Combine(tempFramesDir, "frame_%05d.png");
                string ffArgs = string.IsNullOrEmpty(wavAbs)
                    ? $"-y -framerate {fps} -i \"{inputPattern}\" -vf \"{vf}\" -c:v libx264 -pix_fmt yuv420p -crf 20 -movflags +faststart \"{outputMp4Abs}\""
                    : $"-y -framerate {fps} -i \"{inputPattern}\" -i \"{wavAbs}\" -vf \"{vf}\" -c:v libx264 -pix_fmt yuv420p -crf 20 -c:a aac -b:a 128k -ar 44100 -shortest -movflags +faststart \"{outputMp4Abs}\"";

                RunProcess(DefaultFfmpegPath, ffArgs, out _, out string ffErr);
                long fileBytes = new FileInfo(outputMp4Abs).Length;

                Debug.Log($"LIPSYNC_PREVIEW_DIAG: Output={outputMp4Arg} {outW}x{outH} {fps}fps Frames={totalFrames} Dur={dur.ToString("F3", CultureInfo.InvariantCulture)}s Size={fileBytes}B OutOfFrame={outOfFrameFrames} AudioMuxed={(!string.IsNullOrEmpty(wavAbs))}");

                string json = "{"
                    + $"\"mp4\":\"{EscapeJson(outputMp4Arg.Replace('\\', '/'))}\","
                    + $"\"width\":{outW},\"height\":{outH},\"fps\":{fps},\"frames\":{totalFrames},"
                    + $"\"duration_sec\":{dur.ToString("F3", CultureInfo.InvariantCulture)},"
                    + $"\"file_size_bytes\":{fileBytes},"
                    + $"\"audio_muxed\":{(!string.IsNullOrEmpty(wavAbs) ? "true" : "false")},"
                    + $"\"out_of_frame_frames\":{outOfFrameFrames},"
                    + $"\"mats_with_tex\":{matsWithTex},\"mats_total\":{matsTotal},\"err_shaders\":{errShaders}"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);

                if (outOfFrameFrames > 0)
                    throw new InvalidOperationException($"Framing gate failed: outOfFrameFrames={outOfFrameFrames}");
            }
            catch (Exception ex)
            {
                Debug.LogError("LIPSYNC_PREVIEW_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
            finally
            {
                foreach (var entry in origForceRecalc)
                {
                    if (entry.smr != null)
                    {
                        entry.smr.forceMatrixRecalculationPerRender = entry.force;
                        entry.smr.updateWhenOffscreen = entry.offscreen;
                    }
                }
                UnityPreviewRecorderTool.RestoreSwappedMaterials(swappedMats);
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (tileTex != null) UnityEngine.Object.DestroyImmediate(tileTex);
                if (composedTex != null) UnityEngine.Object.DestroyImmediate(composedTex);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (!string.IsNullOrEmpty(tempFramesDir) && Directory.Exists(tempFramesDir))
                {
                    try { Directory.Delete(tempFramesDir, true); } catch { }
                }
            }
        }

        // ------------------------------------------------------------------
        // 3.5 Combined Multi-Clip Reel Preview MP4 (Raw-Pipe to ffmpeg + Frame-Exact Audio)
        // ------------------------------------------------------------------
        public static void RecordLipsyncReelPreviewBatch()
        {
            string tempAudioWav = "";
            GameObject camGo = null;
            RenderTexture rt = null;
            Texture2D tileTex = null;
            Texture2D composedTex = null;
            List<(Material mat, Shader origSh, int origQ)> swappedMats = null;
            var origForceRecalc = new List<(SkinnedMeshRenderer smr, bool force, bool offscreen)>();

            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));

                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string voicesFolder = GetArg(args, "-voicesFolder", "Assets/GameCharacters/Common/Lipsync/Voices").TrimEnd('/');
                string includePrefix = GetArg(args, "-includePrefix", "");
                string excludePrefix = GetArg(args, "-excludePrefix", "");
                string outputMp4Arg = GetArg(args, "-outputMp4", "work_unity/previews/lipsync_all23_reel_v01.mp4");
                int fps = int.Parse(GetArg(args, "-fps", "30"), CultureInfo.InvariantCulture);
                int tileW = int.Parse(GetArg(args, "-tileW", "400"), CultureInfo.InvariantCulture);
                int tileH = int.Parse(GetArg(args, "-tileH", "420"), CultureInfo.InvariantCulture);
                int topPad = 40;
                int gapFrames = int.Parse(GetArg(args, "-gapFrames", "6"), CultureInfo.InvariantCulture);
                float sideAzDeg = ParseFloat(GetArg(args, "-sideAzDeg", "26.0"), 26f);
                float camFov = ParseFloat(GetArg(args, "-fov", "26.0"), 26f);
                float camDist = ParseFloat(GetArg(args, "-camDist", "0.52"), 0.52f);
                float focusYOffset = ParseFloat(GetArg(args, "-focusYOffset", "0.025"), 0.025f);
                int crf = int.Parse(GetArg(args, "-crf", "23"), CultureInfo.InvariantCulture);
                int maxVideoKbps = int.Parse(GetArg(args, "-maxVideoKbps", "380"), CultureInfo.InvariantCulture);
                int audioKbps = int.Parse(GetArg(args, "-audioKbps", "56"), CultureInfo.InvariantCulture);

                if (!File.Exists(DefaultFfmpegPath))
                    throw new FileNotFoundException("ffmpeg not found: " + DefaultFfmpegPath);

                // Collect all baked .anim + matching .wav pairs in deterministic alphabetical order
                string[] animGuids = AssetDatabase.FindAssets("t:AnimationClip", new[] { voicesFolder });
                var entries = new List<(string clipId, AnimationClip anim, AudioClip audio)>();
                foreach (string guid in animGuids)
                {
                    string animPath = AssetDatabase.GUIDToAssetPath(guid);
                    if (!animPath.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)) continue;
                    string clipId = Path.GetFileNameWithoutExtension(animPath);
                    if (!string.IsNullOrEmpty(includePrefix) && !clipId.StartsWith(includePrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.IsNullOrEmpty(excludePrefix) && clipId.StartsWith(excludePrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    string wavPath = $"{voicesFolder}/{clipId}.wav";
                    var anim = AssetDatabase.LoadAssetAtPath<AnimationClip>(animPath);
                    var audio = AssetDatabase.LoadAssetAtPath<AudioClip>(wavPath);
                    if (anim != null && audio != null)
                    {
                        audio.LoadAudioData();
                        entries.Add((clipId, anim, audio));
                    }
                }
                entries = entries.OrderBy(e => e.clipId, StringComparer.OrdinalIgnoreCase).ToList();
                if (entries.Count == 0)
                    throw new InvalidOperationException("No AnimationClip+AudioClip pairs found in " + voicesFolder);

                string outputMp4Abs = Path.IsPathRooted(outputMp4Arg)
                    ? outputMp4Arg
                    : Path.GetFullPath(Path.Combine(projectRoot, outputMp4Arg));
                Directory.CreateDirectory(Path.GetDirectoryName(outputMp4Abs));

                // Build ONE frame-exact concatenated 44100Hz mono 16-bit PCM WAV matching exact frame counts
                const int sampleRate = 44100;
                var timeline = new List<(string clipId, AnimationClip anim, int clipFrames, int gapAfter)>();
                var pcmAll = new List<float>();
                int totalFrames = 0;
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    int clipFrames = Mathf.Max(1, Mathf.CeilToInt(e.anim.length * fps));
                    int gAfter = (i < entries.Count - 1) ? gapFrames : 0;
                    timeline.Add((e.clipId, e.anim, clipFrames, gAfter));

                    int slotSamples = (int)Math.Round((clipFrames + gAfter) * (double)sampleRate / fps);
                    float[] clipSamples = new float[e.audio.samples * e.audio.channels];
                    e.audio.GetData(clipSamples, 0);
                    int srcMonoCount = e.audio.samples;
                    int ch = Mathf.Max(1, e.audio.channels);
                    int copyCount = Mathf.Min(slotSamples, srcMonoCount);
                    for (int s = 0; s < copyCount; s++)
                        pcmAll.Add(clipSamples[s * ch]);
                    for (int s = copyCount; s < slotSamples; s++)
                        pcmAll.Add(0f);

                    totalFrames += clipFrames + gAfter;
                }

                tempAudioWav = Path.Combine(projectRoot, "work_unity", "tmp_lipsync_reel_audio_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".wav");
                Directory.CreateDirectory(Path.GetDirectoryName(tempAudioWav));
                WriteMono16BitWav(tempAudioWav, pcmAll, sampleRate);

                // Open scene & setup character cleanly
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                GameObject targetRoot = null;
                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (harness != null)
                {
                    harness.PrepareDeterministicDemo();
                    harness.SelectVariant(0);
                    if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                    if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                    if (harness.variantInstances != null && harness.variantInstances.Length > 0)
                        targetRoot = harness.variantInstances[0];
                }
                if (targetRoot == null) targetRoot = FindPrimaryCharacterInScene();
                if (targetRoot == null) throw new InvalidOperationException("No Milltina character found in scene: " + scenePath);

                foreach (var anim in targetRoot.GetComponentsInChildren<Animator>(true)) anim.enabled = false;
                foreach (var mb in targetRoot.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null) continue;
                    string tn = mb.GetType().Name;
                    if (tn.Contains("Controller") || tn.Contains("Harness") || tn.Contains("Rig") || tn.Contains("Bridge"))
                        mb.enabled = false;
                }

                var smrs = targetRoot.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                VerifyMaterialsAndFindFaceSmr(targetRoot, out SkinnedMeshRenderer faceSmr, out int matsWithTex, out int matsTotal, out int errShaders);
                if (errShaders > 0 || matsWithTex < matsTotal)
                    throw new InvalidOperationException($"Material/Texture gate failed: MatsWithTex={matsWithTex}/{matsTotal} ErrShaders={errShaders}");

                swappedMats = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(smrs);
                foreach (var smr in smrs)
                {
                    origForceRecalc.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                }

                Transform headBone = FindHeadBone(targetRoot);
                if (headBone == null) throw new InvalidOperationException("Head bone not found on " + targetRoot.name);
                Vector3 faceFocus = headBone.position + Vector3.up * focusYOffset;
                Vector3 charForward = targetRoot.transform.forward;
                Vector3 charRight = targetRoot.transform.right;

                camGo = new GameObject("LipsyncReelCamera");
                var cam = camGo.AddComponent<Camera>();
                cam.fieldOfView = camFov;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 20f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.17f, 0.21f, 1f);

                rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32);
                rt.antiAliasing = 2;
                rt.Create();
                cam.targetTexture = rt;
                tileTex = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);

                // Progressive GPU warm-up per SMR
                PositionCamera(cam, faceFocus, charForward, charRight, 0f, 3f, camDist);
                foreach (var smr in smrs) smr.enabled = false;
                foreach (var smr in smrs)
                {
                    smr.enabled = true;
                    cam.Render();
                    RenderTexture.active = rt;
                    tileTex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                    RenderTexture.active = null;
                    GL.Flush();
                }

                int outW = tileW * 2;
                int outH = tileH + topPad;
                composedTex = new Texture2D(outW, outH, TextureFormat.RGB24, false);
                Color32 bgHeader = new Color32(24, 26, 34, 255);
                Color32[] headerFill = Enumerable.Repeat(bgHeader, outW * topPad).ToArray();
                Color32[] dividerCol = Enumerable.Repeat(new Color32(180, 185, 200, 255), 2 * tileH).ToArray();
                Color32[] vowelColors =
                {
                    new Color32(255, 96, 96, 255),   // A
                    new Color32(255, 200, 72, 255),  // I
                    new Color32(88, 208, 136, 255),  // U
                    new Color32(88, 176, 255, 255),  // E
                    new Color32(204, 120, 255, 255), // O
                };

                // Launch ffmpeg reading raw bottom-up RGB24 frames from stdin + synced WAV audio
                string ffArgs = $"-y -f rawvideo -pix_fmt rgb24 -s {outW}x{outH} -r {fps} -i - -i \"{tempAudioWav}\" "
                    + $"-vf \"vflip\" -c:v libx264 -preset medium -crf {crf} -maxrate {maxVideoKbps}k -bufsize {maxVideoKbps * 2}k -pix_fmt yuv420p "
                    + $"-c:a aac -b:a {audioKbps}k -ac 1 -ar {sampleRate} -shortest -movflags +faststart \"{outputMp4Abs}\"";

                var psi = new ProcessStartInfo
                {
                    FileName = DefaultFfmpegPath,
                    Arguments = ffArgs,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };

                int outOfFrameFrames = 0;
                int[] vowelIndices = new int[JapaneseVowelMap.Length];
                for (int v = 0; v < JapaneseVowelMap.Length; v++)
                    vowelIndices[v] = faceSmr.sharedMesh.GetBlendShapeIndex(JapaneseVowelMap[v].blendShape);

                using (var proc = Process.Start(psi))
                {
                    var errSb = new StringBuilder();
                    proc.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (errSb) errSb.AppendLine(e.Data); };
                    proc.BeginErrorReadLine();
                    Stream stdin = proc.StandardInput.BaseStream;

                    int globalFrame = 0;
                    for (int ci = 0; ci < timeline.Count; ci++)
                    {
                        var item = timeline[ci];
                        AnimationCurve[] curves = ExtractVowelCurves(item.anim, faceSmr, vowelIndices);
                        int slotFrames = item.clipFrames + item.gapAfter;

                        for (int lf = 0; lf < slotFrames; lf++)
                        {
                            bool inGap = lf >= item.clipFrames;
                            float t = inGap ? item.anim.length : Mathf.Min(item.anim.length, (float)lf / fps);

                            for (int v = 0; v < vowelIndices.Length; v++)
                            {
                                if (vowelIndices[v] >= 0)
                                {
                                    float w = (!inGap && curves[v] != null) ? Mathf.Clamp(curves[v].Evaluate(t), 0f, 100f) : 0f;
                                    faceSmr.SetBlendShapeWeight(vowelIndices[v], w);
                                }
                            }

                            // Left tile: Front close-up
                            PositionCamera(cam, faceFocus, charForward, charRight, 0f, 3f, camDist);
                            cam.Render();
                            RenderTexture.active = rt;
                            tileTex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                            RenderTexture.active = null;
                            Color32[] leftPx = tileTex.GetPixels32();

                            Vector3 vpFront = cam.WorldToViewportPoint(faceFocus);
                            if (vpFront.z <= 0f || vpFront.x < 0.1f || vpFront.x > 0.9f || vpFront.y < 0.1f || vpFront.y > 0.9f)
                                outOfFrameFrames++;

                            // Right tile: 3/4 view close-up
                            PositionCamera(cam, faceFocus, charForward, charRight, sideAzDeg, 4f, camDist);
                            cam.Render();
                            RenderTexture.active = rt;
                            tileTex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                            RenderTexture.active = null;
                            Color32[] rightPx = tileTex.GetPixels32();

                            // Compose frame into bottom-up RGB24 Texture2D
                            composedTex.SetPixels32(0, 0, tileW, tileH, leftPx);
                            composedTex.SetPixels32(tileW, 0, tileW, tileH, rightPx);
                            composedTex.SetPixels32(tileW - 1, 0, 2, tileH, dividerCol);
                            composedTex.SetPixels32(0, tileH, outW, topPad, headerFill);

                            // Draw live clip index + name + elapsed timestamp in top header (note: y=tileH+topPad is top of image)
                            float globalSec = (float)globalFrame / fps;
                            int mins = (int)(globalSec / 60f);
                            float secs = globalSec - mins * 60f;
                            string headerLabel = $"[{ci + 1:D2}/{timeline.Count:D2}] {item.clipId.ToUpperInvariant()}  {mins:D2}:{secs:00.0}";
                            DrawPixelTextTopDown(composedTex, 12, 13, 2, headerLabel, new Color32(245, 248, 255, 255));

                            // Draw live A I U E O vowel activation bars on right side of top header
                            int barBaseX = outW - 235;
                            int barSlotW = 42;
                            for (int v = 0; v < vowelIndices.Length; v++)
                            {
                                float w01 = vowelIndices[v] >= 0 ? Mathf.Clamp01(faceSmr.GetBlendShapeWeight(vowelIndices[v]) / 100f) : 0f;
                                int bx = barBaseX + v * (barSlotW + 4);
                                FillRect(composedTex, bx, tileH + 10, barSlotW, 20, new Color32(48, 52, 66, 255));
                                int fillW = Mathf.RoundToInt(w01 * (barSlotW - 4));
                                if (fillW > 0)
                                    FillRect(composedTex, bx + 2, tileH + 12, fillW, 16, vowelColors[v]);
                                DrawPixelTextTopDown(composedTex, bx + 4, 15, 1, JapaneseVowelMap[v].label, new Color32(255, 255, 255, 255));
                            }

                            byte[] rawBytes = composedTex.GetRawTextureData();
                            stdin.Write(rawBytes, 0, rawBytes.Length);
                            globalFrame++;
                        }
                    }

                    stdin.Flush();
                    stdin.Close();
                    proc.WaitForExit();
                    if (proc.ExitCode != 0)
                        throw new InvalidOperationException($"ffmpeg reel encode failed (exit {proc.ExitCode}): {errSb}");
                }

                // Safety check: if file > 7.6 MB, transcode slightly tighter so Discord < 8 MB gate always passes
                long fileBytes = new FileInfo(outputMp4Abs).Length;
                const long safeCapBytes = 7_600_000;
                if (fileBytes > safeCapBytes)
                {
                    float totalDurSec = (float)totalFrames / fps;
                    int targetVideoKbps = Mathf.Clamp((int)((safeCapBytes * 8.0 / totalDurSec / 1000.0) - audioKbps - 25.0), 160, 340);
                    string tmpOut = outputMp4Abs + ".reenc.mp4";
                    RunProcess(DefaultFfmpegPath,
                        $"-y -i \"{outputMp4Abs}\" -c:v libx264 -preset medium -b:v {targetVideoKbps}k -maxrate {targetVideoKbps + 40}k -bufsize {targetVideoKbps * 2}k -pix_fmt yuv420p -c:a copy -movflags +faststart \"{tmpOut}\"",
                        out _, out _);
                    File.Delete(outputMp4Abs);
                    File.Move(tmpOut, outputMp4Abs);
                    fileBytes = new FileInfo(outputMp4Abs).Length;
                }

                float durSec = (float)totalFrames / fps;
                Debug.Log($"LIPSYNC_REEL_DIAG: Output={outputMp4Arg} Clips={timeline.Count} {outW}x{outH} {fps}fps Frames={totalFrames} Dur={durSec.ToString("F2", CultureInfo.InvariantCulture)}s Size={fileBytes}B ({(fileBytes / 1048576f).ToString("F2", CultureInfo.InvariantCulture)}MB) OutOfFrame={outOfFrameFrames}");

                string json = "{"
                    + $"\"mp4\":\"{EscapeJson(outputMp4Arg.Replace('\\', '/'))}\","
                    + $"\"clips\":{timeline.Count},\"width\":{outW},\"height\":{outH},\"fps\":{fps},"
                    + $"\"frames\":{totalFrames},\"duration_sec\":{durSec.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"file_size_bytes\":{fileBytes},\"audio_muxed\":true,"
                    + $"\"out_of_frame_frames\":{outOfFrameFrames},"
                    + $"\"mats_with_tex\":{matsWithTex},\"mats_total\":{matsTotal},\"err_shaders\":{errShaders}"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);

                if (outOfFrameFrames > 0)
                    throw new InvalidOperationException($"Framing gate failed: outOfFrameFrames={outOfFrameFrames}");
            }
            catch (Exception ex)
            {
                Debug.LogError("LIPSYNC_PREVIEW_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
            finally
            {
                foreach (var entry in origForceRecalc)
                {
                    if (entry.smr != null)
                    {
                        entry.smr.forceMatrixRecalculationPerRender = entry.force;
                        entry.smr.updateWhenOffscreen = entry.offscreen;
                    }
                }
                UnityPreviewRecorderTool.RestoreSwappedMaterials(swappedMats);
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (tileTex != null) UnityEngine.Object.DestroyImmediate(tileTex);
                if (composedTex != null) UnityEngine.Object.DestroyImmediate(composedTex);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (!string.IsNullOrEmpty(tempAudioWav) && File.Exists(tempAudioWav))
                {
                    try { File.Delete(tempAudioWav); } catch { }
                }
            }
        }

        private static void WriteMono16BitWav(string path, List<float> samples, int sampleRate)
        {
            int dataBytes = samples.Count * 2;
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataBytes);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write((short)1); // Mono
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataBytes);
                for (int i = 0; i < samples.Count; i++)
                {
                    short pcm = (short)Mathf.RoundToInt(Mathf.Clamp(samples[i], -1f, 1f) * 32767f);
                    bw.Write(pcm);
                }
            }
        }

        private static readonly Dictionary<char, byte[]> PixelFont5x7 = new Dictionary<char, byte[]>
        {
            ['0'] = new byte[] { 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E },
            ['1'] = new byte[] { 0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E },
            ['2'] = new byte[] { 0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F },
            ['3'] = new byte[] { 0x1F, 0x02, 0x04, 0x02, 0x01, 0x11, 0x0E },
            ['4'] = new byte[] { 0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02 },
            ['5'] = new byte[] { 0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E },
            ['6'] = new byte[] { 0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E },
            ['7'] = new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08 },
            ['8'] = new byte[] { 0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E },
            ['9'] = new byte[] { 0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C },
            ['A'] = new byte[] { 0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 },
            ['B'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E },
            ['C'] = new byte[] { 0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E },
            ['D'] = new byte[] { 0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C },
            ['E'] = new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F },
            ['F'] = new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10 },
            ['G'] = new byte[] { 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F },
            ['H'] = new byte[] { 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 },
            ['I'] = new byte[] { 0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E },
            ['J'] = new byte[] { 0x07, 0x02, 0x02, 0x02, 0x02, 0x12, 0x0C },
            ['K'] = new byte[] { 0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11 },
            ['L'] = new byte[] { 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F },
            ['M'] = new byte[] { 0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11 },
            ['N'] = new byte[] { 0x11, 0x11, 0x19, 0x15, 0x13, 0x11, 0x11 },
            ['O'] = new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E },
            ['P'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10 },
            ['Q'] = new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D },
            ['R'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11 },
            ['S'] = new byte[] { 0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E },
            ['T'] = new byte[] { 0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04 },
            ['U'] = new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E },
            ['V'] = new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04 },
            ['W'] = new byte[] { 0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11 },
            ['X'] = new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11 },
            ['Y'] = new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04 },
            ['Z'] = new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F },
            ['['] = new byte[] { 0x0E, 0x08, 0x08, 0x08, 0x08, 0x08, 0x0E },
            [']'] = new byte[] { 0x0E, 0x02, 0x02, 0x02, 0x02, 0x02, 0x0E },
            ['/'] = new byte[] { 0x01, 0x01, 0x02, 0x04, 0x08, 0x10, 0x10 },
            [':'] = new byte[] { 0x00, 0x04, 0x04, 0x00, 0x04, 0x04, 0x00 },
            ['.'] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C },
            ['_'] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x1F },
            ['-'] = new byte[] { 0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00 },
            [' '] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 },
        };

        private static void DrawPixelTextTopDown(Texture2D tex, int x, int yFromTop, int scale, string text, Color32 color)
        {
            if (string.IsNullOrEmpty(text)) return;
            int h = tex.height;
            int w = tex.width;
            int cx = x;
            foreach (char ch in text)
            {
                if (!PixelFont5x7.TryGetValue(char.ToUpperInvariant(ch), out byte[] glyph))
                    glyph = PixelFont5x7[' '];

                for (int row = 0; row < 7; row++)
                {
                    byte bits = glyph[row];
                    for (int col = 0; col < 5; col++)
                    {
                        if ((bits & (1 << (4 - col))) == 0) continue;
                        int px0 = cx + col * scale;
                        int pyTop = yFromTop + row * scale;
                        // Convert top-down y to Unity bottom-up texture y
                        int py0 = h - 1 - (pyTop + scale - 1);
                        if (px0 < 0 || py0 < 0 || px0 + scale > w || py0 + scale > h) continue;
                        FillRect(tex, px0, py0, scale, scale, color);
                    }
                }
                cx += 6 * scale;
            }
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------
        private static string ResolveAudioSource(string projectRoot, string arg)
        {
            if (!string.IsNullOrWhiteSpace(arg))
            {
                string abs = Path.IsPathRooted(arg) ? arg : Path.GetFullPath(Path.Combine(projectRoot, arg));
                if (!File.Exists(abs))
                    throw new FileNotFoundException("Audio source not found: " + abs);
                return abs;
            }

            string audioDir = Path.Combine(projectRoot, "assets_raw", "audio_jp");
            if (!Directory.Exists(audioDir))
                throw new DirectoryNotFoundException("Audio directory not found: " + audioDir);

            var oldest = new DirectoryInfo(audioDir)
                .GetFiles("*.mp3", SearchOption.AllDirectories)
                .OrderBy(f => f.LastWriteTimeUtc)
                .ThenBy(f => f.Name, StringComparer.Ordinal)
                .FirstOrDefault();

            if (oldest == null)
                throw new FileNotFoundException("No .mp3 files found under " + audioDir);
            return oldest.FullName;
        }

        private static void ConvertAndNormalizeAudio(
            string srcAbs, string dstWavAbs, string normalizePeakArg,
            out float origMeanDb, out float origPeakDb, out float appliedGainDb, out float outPeakDb)
        {
            if (!File.Exists(DefaultFfmpegPath))
                throw new FileNotFoundException("ffmpeg not found: " + DefaultFfmpegPath);

            Directory.CreateDirectory(Path.GetDirectoryName(dstWavAbs));

            // Pass 1: Measure original loudness via volumedetect
            RunProcess(DefaultFfmpegPath, $"-hide_banner -i \"{srcAbs}\" -af \"volumedetect\" -f null -", out _, out string vdErr);
            origMeanDb = ParseRegexFloat(vdErr, @"mean_volume:\s*([-0-9.]+)\s*dB", -30f);
            origPeakDb = ParseRegexFloat(vdErr, @"max_volume:\s*([-0-9.]+)\s*dB", -10f);

            appliedGainDb = 0f;
            if (!string.Equals(normalizePeakArg, "none", StringComparison.OrdinalIgnoreCase) &&
                float.TryParse(normalizePeakArg, NumberStyles.Float, CultureInfo.InvariantCulture, out float targetPeakDb))
            {
                if (origPeakDb < targetPeakDb)
                    appliedGainDb = Mathf.Clamp(targetPeakDb - origPeakDb, 0f, 28f);
            }

            string af = appliedGainDb > 0.1f
                ? $"-af \"volume={appliedGainDb.ToString("F2", CultureInfo.InvariantCulture)}dB\" "
                : "";

            // Pass 2: Export deterministic 44100 Hz mono 16-bit PCM WAV
            RunProcess(DefaultFfmpegPath, $"-y -hide_banner -i \"{srcAbs}\" {af}-ac 1 -ar 44100 -c:a pcm_s16le \"{dstWavAbs}\"", out _, out _);

            // Confirm output peak
            RunProcess(DefaultFfmpegPath, $"-hide_banner -i \"{dstWavAbs}\" -af \"volumedetect\" -f null -", out _, out string outErr);
            outPeakDb = ParseRegexFloat(outErr, @"max_volume:\s*([-0-9.]+)\s*dB", origPeakDb + appliedGainDb);
        }

        private static void InvokeOfficialBakedDataBake(BakedData bakedData)
        {
            UnityEditor.Editor ed = UnityEditor.Editor.CreateEditor(bakedData);
            try
            {
                if (ed == null)
                    throw new InvalidOperationException("Failed to create BakedDataEditor.");

                MethodInfo bakeMethod = ed.GetType().GetMethod("Bake", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (bakeMethod == null)
                    throw new MissingMethodException($"{ed.GetType().FullName}.Bake");

                bakeMethod.Invoke(ed, null);
            }
            finally
            {
                if (ed != null) UnityEngine.Object.DestroyImmediate(ed);
            }
        }

        private static Dictionary<string, float> MeasureVowelBlendShapeDisplacementsMm(SkinnedMeshRenderer smr)
        {
            var res = new Dictionary<string, float>();
            Mesh baseMesh = new Mesh();
            Mesh posedMesh = new Mesh();
            try
            {
                foreach (var vm in JapaneseVowelMap)
                {
                    int idx = smr.sharedMesh.GetBlendShapeIndex(vm.blendShape);
                    if (idx >= 0) smr.SetBlendShapeWeight(idx, 0f);
                }
                smr.BakeMesh(baseMesh);
                Vector3[] baseVerts = baseMesh.vertices;

                foreach (var vm in JapaneseVowelMap)
                {
                    int idx = smr.sharedMesh.GetBlendShapeIndex(vm.blendShape);
                    smr.SetBlendShapeWeight(idx, 100f);
                    smr.BakeMesh(posedMesh);
                    Vector3[] verts = posedMesh.vertices;
                    float maxDist = 0f;
                    int n = Mathf.Min(baseVerts.Length, verts.Length);
                    for (int i = 0; i < n; i++)
                    {
                        float d = Vector3.Distance(baseVerts[i], verts[i]);
                        if (d > maxDist) maxDist = d;
                    }
                    smr.SetBlendShapeWeight(idx, 0f);
                    res[vm.blendShape] = maxDist * 1000f;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(baseMesh);
                UnityEngine.Object.DestroyImmediate(posedMesh);
            }
            return res;
        }

        private struct ClipPlaybackDiag
        {
            public int totalFrames;
            public int activeFrames;
            public float activePct;
            public int distinctVowels;
            public float maxMouthDispMm;
            public float meanActiveDispMm;
            public float meanStepDelta;
            public string perVowelSummary;
        }

        private static AnimationCurve[] ExtractVowelCurves(AnimationClip clip, SkinnedMeshRenderer faceSmr, int[] vowelIndices)
        {
            var curves = new AnimationCurve[JapaneseVowelMap.Length];
            var bindings = AnimationUtility.GetCurveBindings(clip);
            for (int v = 0; v < JapaneseVowelMap.Length; v++)
            {
                vowelIndices[v] = faceSmr.sharedMesh.GetBlendShapeIndex(JapaneseVowelMap[v].blendShape);
                string prop = "blendShape." + JapaneseVowelMap[v].blendShape;
                foreach (var b in bindings)
                {
                    if (string.Equals(b.propertyName, prop, StringComparison.Ordinal))
                    {
                        curves[v] = AnimationUtility.GetEditorCurve(clip, b);
                        break;
                    }
                }
            }
            return curves;
        }

        private static ClipPlaybackDiag VerifyBakedClipPlayback(GameObject instance, SkinnedMeshRenderer faceSmr, AnimationClip clip, float fps)
        {
            int[] idx = new int[JapaneseVowelMap.Length];
            AnimationCurve[] curves = ExtractVowelCurves(clip, faceSmr, idx);
            float[] maxW = new float[JapaneseVowelMap.Length];
            int[] actCount = new int[JapaneseVowelMap.Length];

            Mesh baseMesh = new Mesh();
            Mesh curMesh = new Mesh();
            try
            {
                for (int v = 0; v < idx.Length; v++) faceSmr.SetBlendShapeWeight(idx[v], 0f);
                faceSmr.BakeMesh(baseMesh);
                Vector3[] baseVerts = baseMesh.vertices;

                int totalFrames = Mathf.Max(1, Mathf.CeilToInt(clip.length * fps));
                int activeFrames = 0;
                float maxDispMm = 0f;
                float sumActiveDispMm = 0f;
                float sumStepDelta = 0f;
                float[] prevW = new float[idx.Length];

                for (int f = 0; f < totalFrames; f++)
                {
                    float t = Mathf.Min(clip.length, f / fps);
                    float frameSum = 0f;
                    float stepDelta = 0f;
                    for (int v = 0; v < idx.Length; v++)
                    {
                        float w = curves[v] != null ? Mathf.Clamp(curves[v].Evaluate(t), 0f, 100f) : 0f;
                        faceSmr.SetBlendShapeWeight(idx[v], w);
                        if (w > maxW[v]) maxW[v] = w;
                        if (w > 5f) actCount[v]++;
                        frameSum += w;
                        if (f > 0) stepDelta += Mathf.Abs(w - prevW[v]);
                        prevW[v] = w;
                    }
                    if (f > 0) sumStepDelta += stepDelta;

                    if (frameSum > 5f)
                    {
                        activeFrames++;
                        faceSmr.BakeMesh(curMesh);
                        Vector3[] verts = curMesh.vertices;
                        float frameMax = 0f;
                        int n = Mathf.Min(baseVerts.Length, verts.Length);
                        for (int i = 0; i < n; i++)
                        {
                            float d = Vector3.Distance(baseVerts[i], verts[i]);
                            if (d > frameMax) frameMax = d;
                        }
                        float dispMm = frameMax * 1000f;
                        if (dispMm > maxDispMm) maxDispMm = dispMm;
                        sumActiveDispMm += dispMm;
                    }
                }

                int distinct = 0;
                var parts = new List<string>();
                for (int v = 0; v < JapaneseVowelMap.Length; v++)
                {
                    if (maxW[v] > 8f) distinct++;
                    parts.Add($"{JapaneseVowelMap[v].blendShape}:{maxW[v].ToString("F1", CultureInfo.InvariantCulture)}({actCount[v]}f)");
                }

                return new ClipPlaybackDiag
                {
                    totalFrames = totalFrames,
                    activeFrames = activeFrames,
                    activePct = 100f * activeFrames / totalFrames,
                    distinctVowels = distinct,
                    maxMouthDispMm = maxDispMm,
                    meanActiveDispMm = activeFrames > 0 ? sumActiveDispMm / activeFrames : 0f,
                    meanStepDelta = totalFrames > 1 ? sumStepDelta / (totalFrames - 1) : 0f,
                    perVowelSummary = string.Join(", ", parts),
                };
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(baseMesh);
                UnityEngine.Object.DestroyImmediate(curMesh);
            }
        }

        private static void VerifyMaterialsAndFindFaceSmr(
            GameObject root, out SkinnedMeshRenderer faceSmr, out int matsWithTex, out int matsTotal, out int errShaders)
        {
            faceSmr = null;
            matsWithTex = 0;
            matsTotal = 0;
            errShaders = 0;
            int bestBs = -1;
            var seenMats = new HashSet<Material>();

            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMaterials != null)
                {
                    foreach (var mat in smr.sharedMaterials)
                    {
                        if (mat == null) { matsTotal++; errShaders++; continue; }
                        if (!seenMats.Add(mat)) continue;
                        matsTotal++;
                        if (mat.shader == null || mat.shader.name.Contains("Error"))
                        {
                            errShaders++;
                            continue;
                        }
                        bool hasTex = false;
                        int propCount = ShaderUtil.GetPropertyCount(mat.shader);
                        for (int p = 0; p < propCount; p++)
                        {
                            if (ShaderUtil.GetPropertyType(mat.shader, p) == ShaderUtil.ShaderPropertyType.TexEnv &&
                                mat.GetTexture(ShaderUtil.GetPropertyName(mat.shader, p)) != null)
                            {
                                hasTex = true;
                                break;
                            }
                        }
                        if (hasTex) matsWithTex++;
                    }
                }

                if (smr.sharedMesh != null && smr.sharedMesh.blendShapeCount > bestBs &&
                    smr.sharedMesh.GetBlendShapeIndex("あ") >= 0)
                {
                    bestBs = smr.sharedMesh.blendShapeCount;
                    faceSmr = smr;
                }
            }
        }

        private static GameObject FindPrimaryCharacterInScene()
        {
            var roots = SceneManager.GetActiveScene().GetRootGameObjects();
            foreach (var r in roots)
            {
                if (r.activeInHierarchy && r.name.IndexOf("Milltina", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (r.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(s => s.sharedMesh != null && s.sharedMesh.GetBlendShapeIndex("あ") >= 0))
                        return r;
                }
            }
            foreach (var smr in UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsSortMode.None))
            {
                if (smr.gameObject.activeInHierarchy && smr.sharedMesh != null && smr.sharedMesh.GetBlendShapeIndex("あ") >= 0)
                    return smr.transform.root.gameObject;
            }
            return null;
        }

        private static Transform FindHeadBone(GameObject root)
        {
            var anim = root.GetComponentInChildren<Animator>(true);
            if (anim != null && anim.isHuman)
            {
                Transform h = anim.GetBoneTransform(HumanBodyBones.Head);
                if (h != null) return h;
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (string.Equals(t.name, "Head", StringComparison.OrdinalIgnoreCase))
                    return t;
            }
            return null;
        }

        private static void PositionCamera(Camera cam, Vector3 focus, Vector3 forward, Vector3 right, float azDeg, float elDeg, float dist)
        {
            Vector3 fHoriz = new Vector3(forward.x, 0f, forward.z).normalized;
            if (fHoriz.sqrMagnitude < 1e-4f) fHoriz = Vector3.forward;
            Quaternion yaw = Quaternion.AngleAxis(azDeg, Vector3.up);
            Vector3 dir = yaw * fHoriz;
            Vector3 axisRight = Vector3.Cross(Vector3.up, dir).normalized;
            dir = Quaternion.AngleAxis(-elDeg, axisRight) * dir;
            cam.transform.position = focus + dir * dist;
            cam.transform.LookAt(focus, Vector3.up);
        }

        private static void FillRect(Texture2D tex, int x, int y, int w, int h, Color32 col)
        {
            if (w <= 0 || h <= 0) return;
            var px = new Color32[w * h];
            for (int i = 0; i < px.Length; i++) px[i] = col;
            tex.SetPixels32(x, y, w, h, px);
        }

        private static void EnsureAssetFolder(string assetFolderPath)
        {
            string[] parts = assetFolderPath.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        private static void RunProcess(string exe, string arguments, out string stdout, out string stderr)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            using (var proc = Process.Start(psi))
            {
                var errSb = new StringBuilder();
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (errSb) errSb.AppendLine(e.Data); };
                proc.BeginErrorReadLine();
                stdout = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit();
                stderr = errSb.ToString();
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException($"{Path.GetFileName(exe)} failed (exit {proc.ExitCode}): {stderr}");
            }
        }

        private static float ParseRegexFloat(string text, string pattern, float fallback)
        {
            var m = Regex.Match(text ?? "", pattern);
            if (m.Success && float.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                return v;
            return fallback;
        }

        private static string SanitizeAsciiId(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_')
                    sb.Append(c);
                else if (c == '-' || c == ' ')
                    sb.Append('_');
            }
            string cleaned = sb.ToString().Trim('_');
            return string.IsNullOrEmpty(cleaned) ? "audio_sample" : cleaned;
        }

        private static string GetRelativePath(Transform root, Transform target)
        {
            if (target == root) return "";
            var stack = new Stack<string>();
            Transform cur = target;
            while (cur != null && cur != root)
            {
                stack.Push(cur.name);
                cur = cur.parent;
            }
            return string.Join("/", stack);
        }

        private static string GetArg(string[] args, string key, string defaultValue)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return defaultValue;
        }

        private static float ParseFloat(string s, float fallback)
        {
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
        }

        private static string EscapeDrawtext(string s)
        {
            return (s ?? "").Replace("\\", "\\\\").Replace(":", "\\:").Replace("'", "\\'");
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
