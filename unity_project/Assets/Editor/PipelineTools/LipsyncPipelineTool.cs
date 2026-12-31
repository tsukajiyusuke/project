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
using VRGame.Lipsync;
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
                string ffmpegPath = GetArg(args, "-ffmpegPath", DefaultFfmpegPath);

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
                ConvertAndNormalizeAudio(audioSourceAbs, wavAbsPath, normalizePeakArg, out float origMeanDb, out float origPeakDb, out float appliedGainDb, out float outPeakDb, ffmpegPath);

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
                string ffmpegPath = GetArg(args, "-ffmpegPath", DefaultFfmpegPath);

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
                    ConvertAndNormalizeAudio(fi.FullName, wavAbsPath, normalizePeakArg, out _, out float origPeakDb, out float gainDb, out float outPeakDb, ffmpegPath);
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
            FaceAlphaBatchOverride faceAlphaOverride = null;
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
                string ffmpegPath = GetArg(args, "-ffmpegPath", DefaultFfmpegPath);

                if (string.IsNullOrWhiteSpace(animClipPath))
                    throw new ArgumentException("Missing required argument: -animClip <Assets/...anim>");
                if (!File.Exists(ffmpegPath))
                    throw new FileNotFoundException("ffmpeg not found: " + ffmpegPath);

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

                // RTX 50-series TDR guard + semi-transparent face alpha override + forced skinning recalculation guard
                faceAlphaOverride = SwapFaceAlphaToUrpTransparentForBatchmode(faceSmr);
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

                RunProcess(ffmpegPath, ffArgs, out _, out string ffErr);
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
                RestoreFaceAlphaOverride(faceAlphaOverride);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (rt != null)
                {
                    if (RenderTexture.active == rt) RenderTexture.active = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (tileTex != null) UnityEngine.Object.DestroyImmediate(tileTex);
                if (composedTex != null) UnityEngine.Object.DestroyImmediate(composedTex);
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
            FaceAlphaBatchOverride faceAlphaOverride = null;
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
                string ffmpegPath = GetArg(args, "-ffmpegPath", DefaultFfmpegPath);

                if (!File.Exists(ffmpegPath))
                    throw new FileNotFoundException("ffmpeg not found: " + ffmpegPath);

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

                faceAlphaOverride = SwapFaceAlphaToUrpTransparentForBatchmode(faceSmr);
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
                    FileName = ffmpegPath,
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
                    RunProcess(ffmpegPath,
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
                RestoreFaceAlphaOverride(faceAlphaOverride);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (rt != null)
                {
                    if (RenderTexture.active == rt) RenderTexture.active = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (tileTex != null) UnityEngine.Object.DestroyImmediate(tileTex);
                if (composedTex != null) UnityEngine.Object.DestroyImmediate(composedTex);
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
            ['>'] = new byte[] { 0x10, 0x08, 0x04, 0x02, 0x04, 0x08, 0x10 },
            ['<'] = new byte[] { 0x02, 0x04, 0x08, 0x10, 0x08, 0x04, 0x02 },
            ['('] = new byte[] { 0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02 },
            [')'] = new byte[] { 0x08, 0x04, 0x02, 0x02, 0x02, 0x04, 0x08 },
            ['+'] = new byte[] { 0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00 },
            ['='] = new byte[] { 0x00, 0x00, 0x1F, 0x00, 0x1F, 0x00, 0x00 },
            ['^'] = new byte[] { 0x04, 0x0A, 0x11, 0x00, 0x00, 0x00, 0x00 },
            ['~'] = new byte[] { 0x00, 0x00, 0x08, 0x15, 0x02, 0x00, 0x00 },
            ['%'] = new byte[] { 0x19, 0x1A, 0x02, 0x04, 0x08, 0x0B, 0x13 },
            [' '] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 },
        };

        internal static void DrawPixelTextTopDown(Texture2D tex, int x, int yFromTop, int scale, string text, Color32 color)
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
        // 3.8 Labeled BlendShape Contact Sheets (Eyes / Brows / Mouth / Effects -> JPG)
        // ------------------------------------------------------------------
        public static void CaptureBlendShapeContactSheetsBatch()
        {
            GameObject camGo = null;
            RenderTexture rt = null;
            Texture2D tileTex = null;
            List<(Material mat, Shader origSh, int origQ)> swappedMats = null;
            FaceAlphaBatchOverride faceAlphaOverride = null;
            var origForceRecalc = new List<(SkinnedMeshRenderer smr, bool force, bool offscreen)>();

            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));

                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string outDirArg = GetArg(args, "-outDir", "work_unity/previews");
                int tileW = int.Parse(GetArg(args, "-tileW", "260"), CultureInfo.InvariantCulture);
                int tileH = int.Parse(GetArg(args, "-tileH", "236"), CultureInfo.InvariantCulture);
                int labelH = 30;
                int headerH = 42;
                float camFov = ParseFloat(GetArg(args, "-fov", "24.0"), 24f);
                float camDist = ParseFloat(GetArg(args, "-camDist", "0.40"), 0.40f);
                float focusYOffset = ParseFloat(GetArg(args, "-focusYOffset", "0.032"), 0.032f);

                string outDirAbs = Path.IsPathRooted(outDirArg)
                    ? outDirArg
                    : Path.GetFullPath(Path.Combine(projectRoot, outDirArg));
                Directory.CreateDirectory(outDirAbs);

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

                faceAlphaOverride = SwapFaceAlphaToUrpTransparentForBatchmode(faceSmr);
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

                camGo = new GameObject("BlendShapeSheetCamera");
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

                PositionCamera(cam, faceFocus, charForward, charRight, 0f, 2f, camDist);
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

                // Define the 5 sheets: Eyes (28), Brows (22), Mouth 1 (42), Mouth 2 (41), Effects (30)
                var eyeItems = new List<(string label, string[] shapes)>
                {
                    ("00 DEFAULT", Array.Empty<string>()),
                    ("01 eye_close", new[] { "eye_close" }),
                    ("02 eye_joy", new[] { "eye_joy" }),
                    ("03 eye_nagomi_1", new[] { "eye_nagomi_1" }),
                    ("04 eye_nagomi_2", new[] { "eye_nagomi_2" }),
                    ("05 eye_zitome_1", new[] { "eye_zitome_1" }),
                    ("06 eye_zitome_2", new[] { "eye_zitome_2" }),
                    ("07 eye_happy", new[] { "eye_happy" }),
                    ("08 eye_angry_1", new[] { "eye_angry_1" }),
                    ("09 eye_angry_2", new[] { "eye_angry_2" }),
                    ("10 eye_angry_3", new[] { "eye_angry_3" }),
                    ("11 eye_sad_1", new[] { "eye_sad_1" }),
                    ("12 eye_sad_2", new[] { "eye_sad_2" }),
                    ("13 eye_bikkuri", new[] { "eye_bikkuri" }),
                    ("14 eye_pleasure_1", new[] { "eye_pleasure_1" }),
                    ("15 eye_pleasure_2", new[] { "eye_pleasure_2" }),
                    ("16 eye_pleasure_3", new[] { "eye_pleasure_3" }),
                    ("17 eye_doya", new[] { "eye_doya" }),
                    ("18 eye_round", new[] { "eye_round" }),
                    ("19 eye_tsuri_1", new[] { "eye_tsuri_1" }),
                    ("20 eye_tsuri_2", new[] { "eye_tsuri_2" }),
                    ("21 eye_tare_1", new[] { "eye_tare_1" }),
                    ("22 eye_tare_2", new[] { "eye_tare_2" }),
                    ("23 eye_tare_3", new[] { "eye_tare_3" }),
                    ("24 eye_angle_1", new[] { "eye_angle_1" }),
                    ("25 eye_angle_2", new[] { "eye_angle_2" }),
                    ("26 eye_><", new[] { "eye_><" }),
                    ("27 eye_OO", new[] { "eye_OO" }),
                };

                var browItems = new List<(string label, string[] shapes)>
                {
                    ("00 DEFAULT", Array.Empty<string>()),
                    ("01 brow_joy", new[] { "brow_joy" }),
                    ("02 brow_nagomi", new[] { "brow_nagomi" }),
                    ("03 brow_anger_1", new[] { "brow_anger_1" }),
                    ("04 brow_anger_2", new[] { "brow_anger_2" }),
                    ("05 brow_anger_3", new[] { "brow_anger_3" }),
                    ("06 brow_anger_4", new[] { "brow_anger_4" }),
                    ("07 brow_anger_5", new[] { "brow_anger_5" }),
                    ("08 brow_sad_1", new[] { "brow_sad_1" }),
                    ("09 brow_sad_2", new[] { "brow_sad_2" }),
                    ("10 brow_sad_3", new[] { "brow_sad_3" }),
                    ("11 brow_sad_4", new[] { "brow_sad_4" }),
                    ("12 brow_straight", new[] { "brow_straight" }),
                    ("13 brow_surprised", new[] { "brow_surprised" }),
                    ("14 brow_tsuri", new[] { "brow_tsuri" }),
                    ("15 brow_tare", new[] { "brow_tare" }),
                    ("16 brow_up", new[] { "brow_up" }),
                    ("17 brow_down", new[] { "brow_down" }),
                    ("18 brow_dn_head_up", new[] { "brow_down_head_up" }),
                    ("19 brow_dn_head_dn", new[] { "brow_down_head_down" }),
                    ("20 brow_dn_tail_up", new[] { "brow_down_tail_up" }),
                    ("21 brow_dn_tail_dn", new[] { "brow_down_tail_down" }),
                };

                var effectItems = new List<(string label, string[] shapes)>
                {
                    ("00 DEFAULT", Array.Empty<string>()),
                    ("01 cheek_1", new[] { "option_cheek_1" }),
                    ("02 cheek_2", new[] { "option_cheek_2" }),
                    ("03 cheek_3", new[] { "option_cheek_3" }),
                    ("04 cheek_4", new[] { "option_cheek_4" }),
                    ("05 uruuru", new[] { "option_uruuru" }),
                    ("06 tear_top_1", new[] { "option_tear_top_1" }),
                    ("07 tear_top_2", new[] { "option_tear_top_2" }),
                    ("08 tear_top_3", new[] { "option_tear_top_3" }),
                    ("09 tear_under_1", new[] { "option_tear_under_1_L", "option_tear_under_1_R" }),
                    ("10 tear_under_2", new[] { "option_tear_under_2_L", "option_tear_under_2_R" }),
                    ("11 sweat_1", new[] { "option_sweat_1" }),
                    ("12 sweat_2", new[] { "option_sweat_2" }),
                    ("13 sweat_3", new[] { "option_sweat_3" }),
                    ("14 heart", new[] { "option_heart" }),
                    ("15 heart_small", new[] { "option_heart_small" }),
                    ("16 kira", new[] { "option_kira" }),
                    ("17 kira_small", new[] { "option_kira_small" }),
                    ("18 guruguru", new[] { "option_guruguru" }),
                    ("19 dead_eye", new[] { "option_dead eye" }),
                    ("20 white_eye", new[] { "option_white eye" }),
                    ("21 dark_circle", new[] { "option_dark circle" }),
                    ("22 shadow", new[] { "option_shadow" }),
                    ("23 shadow_gray", new[] { "option_shadow_gray" }),
                    ("24 kasumi_1", new[] { "option_kasumi_1" }),
                    ("25 kasumi_2", new[] { "option_kasumi_2_L", "option_kasumi_2_R" }),
                    ("26 lipstick", new[] { "option_lipstick" }),
                    ("27 simple", new[] { "option_simple" }),
                    ("28 satsujin", new[] { "option_satsujin" }),
                    ("29 pupil_heart", new[] { "pupil_shape_heart" }),
                };

                var mouthItems1 = new List<(string label, string[] shapes)>
                {
                    ("00 DEFAULT", Array.Empty<string>()),
                    ("01 mouth_a_1", new[] { "mouth_a_1" }),
                    ("02 mouth_a_2", new[] { "mouth_a_2" }),
                    ("03 mouth_i_1", new[] { "mouth_i_1" }),
                    ("04 mouth_i_2", new[] { "mouth_i_2" }),
                    ("05 mouth_i_3", new[] { "mouth_i_3" }),
                    ("06 mouth_u_1", new[] { "mouth_u_1" }),
                    ("07 mouth_u_2", new[] { "mouth_u_2" }),
                    ("08 mouth_u_3", new[] { "mouth_u_3" }),
                    ("09 mouth_u_4", new[] { "mouth_u_4" }),
                    ("10 mouth_e_1", new[] { "mouth_e_1" }),
                    ("11 mouth_e_2", new[] { "mouth_e_2" }),
                    ("12 mouth_e_3", new[] { "mouth_e_3" }),
                    ("13 mouth_o_1", new[] { "mouth_o_1" }),
                    ("14 mouth_o_2", new[] { "mouth_o_2" }),
                    ("15 mouth_o_3", new[] { "mouth_o_3" }),
                    ("16 mouth_wa_1", new[] { "mouth_wa_1" }),
                    ("17 mouth_wa_2", new[] { "mouth_wa_2" }),
                    ("18 mouth_wa_3", new[] { "mouth_wa_3" }),
                    ("19 mouth_oh", new[] { "mouth_oh" }),
                    ("20 mouth_awawa", new[] { "mouth_awawa" }),
                    ("21 mouth_hawawa", new[] { "mouth_hawawa" }),
                    ("22 unwilling_1", new[] { "mouth_unwilling_1" }),
                    ("23 unwilling_2", new[] { "mouth_unwilling_2" }),
                    ("24 unwilling_3", new[] { "mouth_unwilling_3" }),
                    ("25 mouth_^_1", new[] { "mouth_\u2227_1" }),
                    ("26 mouth_^_2", new[] { "mouth_\u2227_2" }),
                    ("27 mouth_^_3", new[] { "mouth_\u2227_3" }),
                    ("28 mouth_V_1", new[] { "mouth_V_1" }),
                    ("29 mouth_V_2", new[] { "mouth_V_2" }),
                    ("30 mouth_m(s)", new[] { "mouth_m" }),
                    ("31 mouth_M(L)", new[] { "mouth_M" }),
                    ("32 omega_1", new[] { "mouth_\u03C9_1" }),
                    ("33 omegaO_1", new[] { "mouth_\u03C9\u3007_1" }),
                    ("34 omegaO_2", new[] { "mouth_\u03C9\u3007_2" }),
                    ("35 omegaO_3", new[] { "mouth_\u03C9\u3007_3" }),
                    ("36 omegaO_4", new[] { "mouth_\u03C9\u3007_4" }),
                    ("37 tri_1", new[] { "mouth_\u25B2_1" }),
                    ("38 tri_2", new[] { "mouth_\u25B2_2" }),
                    ("39 tri_3", new[] { "mouth_\u25B2_3" }),
                    ("40 circle", new[] { "mouth_\u3007" }),
                    ("41 ~(happy)", new[] { "mouth_~(happy)" }),
                };

                var mouthItems2 = new List<(string label, string[] shapes)>
                {
                    ("00 DEFAULT", Array.Empty<string>()),
                    ("42 ~(sad)", new[] { "mouth_~(sad)" }),
                    ("43 sq_1", new[] { "mouth_\u25A1_1" }),
                    ("44 sq_2", new[] { "mouth_\u25A1_2" }),
                    ("45 sq_3", new[] { "mouth_\u25A1_3" }),
                    ("46 dia_1", new[] { "mouth_\u25C7_1" }),
                    ("47 dia_2", new[] { "mouth_\u25C7_2" }),
                    ("48 sexy_1", new[] { "mouth_sexy_1" }),
                    ("49 sexy_2", new[] { "mouth_sexy_2" }),
                    ("50 mesugaki", new[] { "mouth_mesugaki" }),
                    ("51 smirk_1", new[] { "mouth_smirk_1" }),
                    ("52 smirk_2", new[] { "mouth_smirk_2" }),
                    ("53 happy_1", new[] { "mouth_happy_1" }),
                    ("54 happy_2", new[] { "mouth_happy_2" }),
                    ("55 anger_1", new[] { "mouth_anger_1" }),
                    ("56 anger_2", new[] { "mouth_anger_2" }),
                    ("57 anger_3", new[] { "mouth_anger_3" }),
                    ("58 calm_1", new[] { "mouth_calm_1" }),
                    ("59 calm_2", new[] { "mouth_calm_2" }),
                    ("60 sad_1", new[] { "mouth_sad_1" }),
                    ("61 sad_2", new[] { "mouth_sad_2" }),
                    ("62 grin_1", new[] { "mouth_grin_1_L", "mouth_grin_1_R" }),
                    ("63 grin_2", new[] { "mouth_grin_2_L", "mouth_grin_2_R" }),
                    ("64 grimaced", new[] { "mouth_grimaced_L", "mouth_grimaced_R" }),
                    ("65 crooked_1", new[] { "mouth_crooked_1_L", "mouth_crooked_1_R" }),
                    ("66 crooked_2", new[] { "mouth_crooked_2_L", "mouth_crooked_2_R" }),
                    ("67 mouth_H_1", new[] { "mouth_H_1" }),
                    ("68 mouth_H_2", new[] { "mouth_H_2" }),
                    ("69 pero_1", new[] { "mouth_pero_1" }),
                    ("70 pero_2", new[] { "mouth_pero_2" }),
                    ("71 pero_3", new[] { "mouth_pero_3" }),
                    ("72 tongue_1", new[] { "mouth_tongue_1" }),
                    ("73 tongue_2", new[] { "mouth_tongue_2" }),
                    ("74 tongue_3", new[] { "mouth_tongue_3" }),
                    ("75 tongue_4", new[] { "mouth_tongue_4" }),
                    ("76 tongue_5", new[] { "mouth_tongue_5" }),
                    ("77 tongue_6", new[] { "mouth_tongue_6" }),
                    ("78 tako_1", new[] { "mouth_tako_1" }),
                    ("79 tako_2", new[] { "mouth_tako_2" }),
                    ("80 tako_2_tng", new[] { "mouth_tako_2(tongue out)" }),
                    ("81 tako_3", new[] { "mouth_tako_3" }),
                };

                var sheets = new (string fileBase, string headerTitle, int cols, float yDelta, float distMul, List<(string label, string[] shapes)> items)[]
                {
                    ("milltina_sheet_01_eyes", "MILLTINA EYE BLENDSHAPES (WEIGHT=100) [00-27]", 7, 0f, 1.0f, eyeItems),
                    ("milltina_sheet_02_brows", "MILLTINA BROW BLENDSHAPES (WEIGHT=100) [00-21]", 6, 0f, 1.0f, browItems),
                    ("milltina_sheet_03_mouth_1", "MILLTINA MOUTH BLENDSHAPES PART 1 (WEIGHT=100) [00 / 01-41]", 7, -0.012f, 0.94f, mouthItems1),
                    ("milltina_sheet_04_mouth_2", "MILLTINA MOUTH BLENDSHAPES PART 2 (WEIGHT=100) [00 / 42-81]", 7, -0.012f, 0.94f, mouthItems2),
                    ("milltina_sheet_05_effects", "MILLTINA EXPRESSION EFFECTS (WEIGHT=100) [00-29]", 6, 0f, 1.0f, effectItems),
                };

                var outFiles = new List<string>();
                long totalBytes = 0;
                int missingShapes = 0;

                foreach (var sh in sheets)
                {
                    PositionCamera(cam, faceFocus + Vector3.up * sh.yDelta, charForward, charRight, 0f, 2f, camDist * sh.distMul);
                    int cols = sh.cols;
                    int rows = Mathf.CeilToInt((float)sh.items.Count / cols);
                    int cellW = tileW;
                    int cellH = tileH + labelH;
                    int sheetW = cols * cellW;
                    int sheetH = headerH + rows * cellH;

                    var sheetTex = new Texture2D(sheetW, sheetH, TextureFormat.RGB24, false);
                    try
                    {
                        Color32 bg = new Color32(22, 24, 32, 255);
                        sheetTex.SetPixels32(Enumerable.Repeat(bg, sheetW * sheetH).ToArray());

                        // Header bar
                        FillRect(sheetTex, 0, sheetH - headerH, sheetW, headerH, new Color32(16, 18, 26, 255));
                        DrawPixelTextTopDown(sheetTex, 14, 14, 2, sh.headerTitle, new Color32(255, 255, 255, 255));

                        float lumaSum = 0f;
                        int lumaCount = 0;

                        for (int idx = 0; idx < sh.items.Count; idx++)
                        {
                            var entry = sh.items[idx];
                            // Zero all blendShapes on faceSmr cleanly before setting target shapes
                            int bsTotal = faceSmr.sharedMesh.blendShapeCount;
                            for (int b = 0; b < bsTotal; b++)
                                if (faceSmr.GetBlendShapeWeight(b) != 0f) faceSmr.SetBlendShapeWeight(b, 0f);

                            foreach (string sn in entry.shapes)
                            {
                                int bIdx = faceSmr.sharedMesh.GetBlendShapeIndex(sn);
                                if (bIdx < 0)
                                {
                                    Debug.LogWarning("LIPSYNC_SHEET_WARN: Missing BlendShape " + sn);
                                    missingShapes++;
                                }
                                else
                                {
                                    faceSmr.SetBlendShapeWeight(bIdx, 100f);
                                }
                            }

                            cam.Render();
                            RenderTexture.active = rt;
                            tileTex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                            RenderTexture.active = null;
                            Color32[] px = tileTex.GetPixels32();

                            // Quick non-black check on center pixel block
                            Color32 mid = px[(tileH / 2) * tileW + (tileW / 2)];
                            lumaSum += 0.299f * mid.r + 0.587f * mid.g + 0.114f * mid.b;
                            lumaCount++;

                            int col = idx % cols;
                            int row = idx / cols;
                            int cellX = col * cellW;
                            // Top-down row -> Unity bottom-up y
                            int cellTopFromTop = headerH + row * cellH;
                            int cellBottomY = sheetH - (cellTopFromTop + cellH);

                            // Place face image at bottom of cell, label strip at top of cell
                            sheetTex.SetPixels32(cellX, cellBottomY, tileW, tileH, px);
                            FillRect(sheetTex, cellX, cellBottomY + tileH, cellW, labelH, new Color32(30, 34, 46, 255));
                            // Subtle cell border
                            FillRect(sheetTex, cellX, cellBottomY, 1, cellH, new Color32(70, 76, 94, 255));
                            FillRect(sheetTex, cellX, cellBottomY, cellW, 1, new Color32(70, 76, 94, 255));

                            int scale = entry.label.Length <= 20 ? 2 : 1;
                            int yOff = scale == 2 ? 8 : 11;
                            DrawPixelTextTopDown(sheetTex, cellX + 6, cellTopFromTop + yOff, scale, entry.label, new Color32(240, 245, 255, 255));
                        }

                        // Reset all BlendShapes back to 0
                        for (int b = 0; b < faceSmr.sharedMesh.blendShapeCount; b++)
                            if (faceSmr.GetBlendShapeWeight(b) != 0f) faceSmr.SetBlendShapeWeight(b, 0f);

                        // Save crisp JPEG (q93) so all 3 sheets combined stay well under 2 MB for fast Discord upload
                        byte[] jpg = sheetTex.EncodeToJPG(93);
                        string absPath = Path.Combine(outDirAbs, sh.fileBase + ".jpg");
                        File.WriteAllBytes(absPath, jpg);
                        string relPath = Path.Combine(outDirArg, sh.fileBase + ".jpg").Replace('\\', '/');
                        outFiles.Add(relPath);
                        totalBytes += jpg.Length;
                        float avgCenterLuma = lumaCount > 0 ? lumaSum / lumaCount : 0f;

                        Debug.Log($"LIPSYNC_SHEET_DIAG: {relPath} {sheetW}x{sheetH} tiles={sh.items.Count} size={jpg.Length}B avgCenterLuma={avgCenterLuma.ToString("F1", CultureInfo.InvariantCulture)}");
                        if (avgCenterLuma < 20f)
                            throw new InvalidOperationException($"Rendered sheet appears black: {relPath} avgCenterLuma={avgCenterLuma}");
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(sheetTex);
                    }
                }

                string json = "{"
                    + $"\"pass\":{(missingShapes == 0 && totalBytes < 8_000_000 ? "true" : "false")},"
                    + $"\"sheets\":[{string.Join(",", outFiles.Select(f => "\"" + EscapeJson(f) + "\""))}],"
                    + $"\"total_bytes\":{totalBytes},\"missing_shapes\":{missingShapes},"
                    + $"\"mats_with_tex\":{matsWithTex},\"mats_total\":{matsTotal},\"err_shaders\":{errShaders}"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
            }
            catch (Exception ex)
            {
                Debug.LogError("LIPSYNC_SHEET_ERROR: " + ex);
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
                RestoreFaceAlphaOverride(faceAlphaOverride);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (rt != null)
                {
                    if (RenderTexture.active == rt) RenderTexture.active = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (tileTex != null) UnityEngine.Object.DestroyImmediate(tileTex);
            }
        }

        // ------------------------------------------------------------------
        // 3.9 Parameterized Custom BlendShape Preset Contact Sheet (-items)
        //     Format: "LABEL:shapeA=weightA+shapeB=weightB|LABEL2:..."
        // ------------------------------------------------------------------
        public static void CaptureCustomPresetSheetBatch()
        {
            GameObject camGo = null;
            RenderTexture rt = null;
            Texture2D tileTex = null;
            Texture2D sheetTex = null;
            List<(Material mat, Shader origSh, int origQ)> swappedMats = null;
            FaceAlphaBatchOverride faceAlphaOverride = null;
            var origForceRecalc = new List<(SkinnedMeshRenderer smr, bool force, bool offscreen)>();
            Transform pitchedLeftEye = null;
            Transform pitchedRightEye = null;
            Quaternion origLeftEyeRot = Quaternion.identity;
            Quaternion origRightEyeRot = Quaternion.identity;

            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));

                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string outputJpgArg = GetArg(args, "-outputJpg", "work_unity/previews/milltina_custom_preset_sheet.jpg");
                string headerTitle = GetArg(args, "-title", "MILLTINA CUSTOM BLENDSHAPE PRESETS");
                string itemsSpec = GetArg(args, "-items", "");
                int cols = int.Parse(GetArg(args, "-cols", "4"), CultureInfo.InvariantCulture);
                int tileW = int.Parse(GetArg(args, "-tileW", "420"), CultureInfo.InvariantCulture);
                int tileH = int.Parse(GetArg(args, "-tileH", "400"), CultureInfo.InvariantCulture);
                int labelH = 34;
                int headerH = 44;
                float camFov = ParseFloat(GetArg(args, "-fov", "24.0"), 24f);
                float camDist = ParseFloat(GetArg(args, "-camDist", "0.40"), 0.40f);
                float focusYOffset = ParseFloat(GetArg(args, "-focusYOffset", "0.026"), 0.026f);
                float eyePitchUpDeg = ParseFloat(GetArg(args, "-eyePitchUpDeg", "0.0"), 0f);

                if (string.IsNullOrWhiteSpace(itemsSpec))
                    throw new ArgumentException("Missing required argument: -items \"LABEL:shape=weight+...|...\"");

                var entries = new List<(string label, List<(string name, float weight)> shapes)>();
                foreach (string rawItem in itemsSpec.Split('|'))
                {
                    if (string.IsNullOrWhiteSpace(rawItem)) continue;
                    int colon = rawItem.IndexOf(':');
                    string label = colon >= 0 ? rawItem.Substring(0, colon).Trim() : rawItem.Trim();
                    string shapePart = colon >= 0 ? rawItem.Substring(colon + 1).Trim() : "";
                    var shapeList = new List<(string name, float weight)>();
                    if (!string.IsNullOrEmpty(shapePart))
                    {
                        foreach (string tok in shapePart.Split('+'))
                        {
                            if (string.IsNullOrWhiteSpace(tok)) continue;
                            int eq = tok.IndexOf('=');
                            string sn = eq >= 0 ? tok.Substring(0, eq).Trim() : tok.Trim();
                            float w = eq >= 0 ? ParseFloat(tok.Substring(eq + 1).Trim(), 100f) : 100f;
                            if (!string.IsNullOrEmpty(sn))
                                shapeList.Add((sn, Mathf.Clamp(w, 0f, 100f)));
                        }
                    }
                    entries.Add((label, shapeList));
                }
                if (entries.Count == 0)
                    throw new ArgumentException("Parsed 0 items from -items specification.");

                string outAbs = Path.IsPathRooted(outputJpgArg)
                    ? outputJpgArg
                    : Path.GetFullPath(Path.Combine(projectRoot, outputJpgArg));
                Directory.CreateDirectory(Path.GetDirectoryName(outAbs));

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
                    throw new InvalidOperationException($"Material gate failed: MatsWithTex={matsWithTex}/{matsTotal} ErrShaders={errShaders}");

                faceAlphaOverride = SwapFaceAlphaToUrpTransparentForBatchmode(faceSmr);
                swappedMats = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(smrs);
                foreach (var smr in smrs)
                {
                    origForceRecalc.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                }

                Transform headBone = FindHeadBone(targetRoot);
                if (headBone == null) throw new InvalidOperationException("Head bone not found on " + targetRoot.name);
                if (Mathf.Abs(eyePitchUpDeg) > 1e-3f)
                {
                    Transform lEye = FindChildBoneByName(targetRoot, "LeftEye");
                    Transform rEye = FindChildBoneByName(targetRoot, "RightEye");
                    Vector3 rightW = (lEye != null && rEye != null) ? (rEye.position - lEye.position).normalized : headBone.right;
                    if (lEye != null)
                    {
                        pitchedLeftEye = lEye;
                        origLeftEyeRot = lEye.localRotation;
                        Vector3 ax = lEye.parent != null ? lEye.parent.InverseTransformDirection(rightW).normalized : rightW;
                        lEye.localRotation = Quaternion.AngleAxis(-eyePitchUpDeg, ax) * lEye.localRotation;
                    }
                    if (rEye != null)
                    {
                        pitchedRightEye = rEye;
                        origRightEyeRot = rEye.localRotation;
                        Vector3 ax = rEye.parent != null ? rEye.parent.InverseTransformDirection(rightW).normalized : rightW;
                        rEye.localRotation = Quaternion.AngleAxis(-eyePitchUpDeg, ax) * rEye.localRotation;
                    }
                }
                Vector3 faceFocus = headBone.position + Vector3.up * focusYOffset;
                Vector3 charForward = targetRoot.transform.forward;
                Vector3 charRight = targetRoot.transform.right;

                camGo = new GameObject("CustomPresetSheetCamera");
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

                PositionCamera(cam, faceFocus, charForward, charRight, 0f, 2f, camDist);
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

                cols = Mathf.Clamp(cols, 1, entries.Count);
                int rows = Mathf.CeilToInt((float)entries.Count / cols);
                int cellW = tileW;
                int cellH = tileH + labelH;
                int sheetW = cols * cellW;
                int sheetH = headerH + rows * cellH;

                sheetTex = new Texture2D(sheetW, sheetH, TextureFormat.RGB24, false);
                Color32 bg = new Color32(22, 24, 32, 255);
                sheetTex.SetPixels32(Enumerable.Repeat(bg, sheetW * sheetH).ToArray());
                FillRect(sheetTex, 0, sheetH - headerH, sheetW, headerH, new Color32(16, 18, 26, 255));
                DrawPixelTextTopDown(sheetTex, 14, 15, 2, headerTitle, new Color32(255, 255, 255, 255));

                int missingShapes = 0;
                float lumaSum = 0f;
                int bsTotal = faceSmr.sharedMesh.blendShapeCount;

                for (int idx = 0; idx < entries.Count; idx++)
                {
                    var entry = entries[idx];
                    for (int b = 0; b < bsTotal; b++)
                        if (faceSmr.GetBlendShapeWeight(b) != 0f) faceSmr.SetBlendShapeWeight(b, 0f);

                    foreach (var sh in entry.shapes)
                    {
                        int bIdx = faceSmr.sharedMesh.GetBlendShapeIndex(sh.name);
                        if (bIdx < 0)
                        {
                            Debug.LogWarning("LIPSYNC_SHEET_WARN: Missing BlendShape " + sh.name);
                            missingShapes++;
                        }
                        else
                        {
                            faceSmr.SetBlendShapeWeight(bIdx, sh.weight);
                        }
                    }

                    cam.Render();
                    RenderTexture.active = rt;
                    tileTex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                    RenderTexture.active = null;
                    Color32[] px = tileTex.GetPixels32();

                    Color32 mid = px[(tileH / 2) * tileW + (tileW / 2)];
                    lumaSum += 0.299f * mid.r + 0.587f * mid.g + 0.114f * mid.b;

                    int col = idx % cols;
                    int row = idx / cols;
                    int cellX = col * cellW;
                    int cellTopFromTop = headerH + row * cellH;
                    int cellBottomY = sheetH - (cellTopFromTop + cellH);

                    sheetTex.SetPixels32(cellX, cellBottomY, tileW, tileH, px);
                    FillRect(sheetTex, cellX, cellBottomY + tileH, cellW, labelH, new Color32(30, 34, 46, 255));
                    FillRect(sheetTex, cellX, cellBottomY, 1, cellH, new Color32(70, 76, 94, 255));
                    FillRect(sheetTex, cellX, cellBottomY, cellW, 1, new Color32(70, 76, 94, 255));

                    int scale = entry.label.Length <= 30 ? 2 : 1;
                    int yOff = scale == 2 ? 10 : 13;
                    DrawPixelTextTopDown(sheetTex, cellX + 8, cellTopFromTop + yOff, scale, entry.label, new Color32(240, 245, 255, 255));
                }

                for (int b = 0; b < bsTotal; b++)
                    if (faceSmr.GetBlendShapeWeight(b) != 0f) faceSmr.SetBlendShapeWeight(b, 0f);

                byte[] jpg = sheetTex.EncodeToJPG(94);
                File.WriteAllBytes(outAbs, jpg);
                float avgLuma = lumaSum / entries.Count;
                string relOut = outputJpgArg.Replace('\\', '/');

                Debug.Log($"LIPSYNC_SHEET_DIAG: {relOut} {sheetW}x{sheetH} tiles={entries.Count} size={jpg.Length}B avgCenterLuma={avgLuma.ToString("F1", CultureInfo.InvariantCulture)} missing={missingShapes}");
                if (avgLuma < 20f)
                    throw new InvalidOperationException($"Rendered sheet appears black: {relOut} avgCenterLuma={avgLuma}");

                string json = "{"
                    + $"\"pass\":{(missingShapes == 0 && jpg.Length < 8_000_000 ? "true" : "false")},"
                    + $"\"sheet\":\"{EscapeJson(relOut)}\","
                    + $"\"width\":{sheetW},\"height\":{sheetH},\"tiles\":{entries.Count},"
                    + $"\"file_size_bytes\":{jpg.Length},\"missing_shapes\":{missingShapes},"
                    + $"\"mats_with_tex\":{matsWithTex},\"mats_total\":{matsTotal},\"err_shaders\":{errShaders}"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
            }
            catch (Exception ex)
            {
                Debug.LogError("LIPSYNC_SHEET_ERROR: " + ex);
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
                if (pitchedLeftEye != null) pitchedLeftEye.localRotation = origLeftEyeRot;
                if (pitchedRightEye != null) pitchedRightEye.localRotation = origRightEyeRot;
                UnityPreviewRecorderTool.RestoreSwappedMaterials(swappedMats);
                RestoreFaceAlphaOverride(faceAlphaOverride);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (sheetTex != null) UnityEngine.Object.DestroyImmediate(sheetTex);
                if (rt != null)
                {
                    if (RenderTexture.active == rt) RenderTexture.active = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (tileTex != null) UnityEngine.Object.DestroyImmediate(tileTex);
            }
        }

        // ------------------------------------------------------------------
        // 4. Workflow B Step 2: Build Voice/Expression Library, Integrate into
        //    Milltina_Base.prefab, and Run Full Quantitative Verification
        // ------------------------------------------------------------------
        private const string DefaultVoiceLibraryPath = "Assets/GameCharacters/Common/Lipsync/Milltina_VoiceExpressionLibrary.asset";
        private const string DefaultVoicesFolder = "Assets/GameCharacters/Common/Lipsync/Voices";
        private const string DefaultVoicesNFolder = "Assets/GameCharacters/Common/Lipsync/Voices_N";
        private const string DefaultSyncMotionClipPath = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_001.anim";

        public static void IntegrateLipsyncAndExpressionBatch()
        {
            GameObject simRoot = null;
            GameObject prefabContents = null;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string prefabPath = GetArg(args, "-prefabPath", DefaultPrefabPath);
                string libraryPath = GetArg(args, "-libraryPath", DefaultVoiceLibraryPath);
                string voicesFolder = GetArg(args, "-voicesFolder", DefaultVoicesFolder);
                string voicesNFolder = GetArg(args, "-voicesNFolder", DefaultVoicesNFolder);
                string bodyMotionPath = GetArg(args, "-bodyMotionClip", DefaultSyncMotionClipPath);
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                bool libraryOnly = string.Equals(GetArg(args, "-libraryOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);

                GameObject basePrefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (basePrefabAsset == null)
                    throw new FileNotFoundException("Base prefab not found: " + prefabPath);

                VerifyMaterialsAndFindFaceSmr(basePrefabAsset, out SkinnedMeshRenderer baseFaceSmr, out int baseMatsTex, out int baseMatsTotal, out int baseErrShaders);
                if (baseFaceSmr == null || baseFaceSmr.sharedMesh == null)
                    throw new InvalidOperationException("Face SMR not found on " + prefabPath);
                if (baseErrShaders > 0 || baseMatsTex < baseMatsTotal)
                    throw new InvalidOperationException($"Material gate failed on {prefabPath}: MatsWithTex={baseMatsTex}/{baseMatsTotal} ErrShaders={baseErrShaders}");

                // 1. Build or load CharacterVoiceExpressionLibrary asset
                CharacterVoiceExpressionLibrary lib = AssetDatabase.LoadAssetAtPath<CharacterVoiceExpressionLibrary>(libraryPath);
                if (!diagnoseOnly)
                {
                    if (lib == null)
                    {
                        EnsureAssetFolder(Path.GetDirectoryName(libraryPath).Replace('\\', '/'));
                        lib = ScriptableObject.CreateInstance<CharacterVoiceExpressionLibrary>();
                        AssetDatabase.CreateAsset(lib, libraryPath);
                    }

                    PopulateVoiceExpressionLibrary(lib, baseFaceSmr, voicesFolder, voicesNFolder);
                    EditorUtility.SetDirty(lib);
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                }
                else if (lib == null)
                {
                    throw new FileNotFoundException("Voice library asset not found (run without -diagnoseOnly first): " + libraryPath);
                }

                // Verify all BlendShapes referenced in library exist on face mesh
                Mesh faceMesh = baseFaceSmr.sharedMesh;
                var missingShapes = new List<string>();
                foreach (string vn in lib.vowelBlendShapeNames)
                    if (faceMesh.GetBlendShapeIndex(vn) < 0) missingShapes.Add(vn);
                foreach (string vn in lib.nSeriesVowelBlendShapeNames)
                    if (faceMesh.GetBlendShapeIndex(vn) < 0) missingShapes.Add(vn);
                foreach (var p in lib.presets)
                {
                    if (!string.IsNullOrEmpty(p.blinkBlendShapeName) && faceMesh.GetBlendShapeIndex(p.blinkBlendShapeName) < 0)
                        missingShapes.Add(p.blinkBlendShapeName);
                    foreach (var s in p.shapes)
                        if (faceMesh.GetBlendShapeIndex(s.blendShapeName) < 0) missingShapes.Add(s.blendShapeName);
                }
                if (missingShapes.Count > 0)
                    throw new InvalidOperationException("Missing BlendShapes on face mesh: " + string.Join(", ", missingShapes));

                int normalClipCount = lib.clips.Count(c => !c.isNSeries);
                int nClipCount = lib.clips.Count(c => c.isNSeries);
                int clipsWithCurves = lib.clips.Count(c =>
                    (c.curveA != null && c.curveA.length > 0) ||
                    (c.curveI != null && c.curveI.length > 0) ||
                    (c.curveU != null && c.curveU.length > 0) ||
                    (c.curveE != null && c.curveE.length > 0) ||
                    (c.curveO != null && c.curveO.length > 0));
                int clipsWithAudio = lib.clips.Count(c => c.audioClip != null);
                int clipsWithBaked = lib.clips.Count(c => c.bakedData != null);

                Debug.Log($"LIPSYNC_INTEGRATE_DIAG: Library={libraryPath} Clips={lib.clips.Count} (Normal={normalClipCount}, N={nClipCount}) Audio={clipsWithAudio}/{lib.clips.Count} Baked={clipsWithBaked}/{lib.clips.Count} Curves={clipsWithCurves}/{lib.clips.Count} Presets={lib.presets.Count} Rules={lib.categoryRules.Count}");

                // 2. Wire AudioSource (on Head bone) & CharacterFaceExpressionController (on root) into Milltina_Base.prefab
                if (!diagnoseOnly && !libraryOnly)
                {
                    prefabContents = PrefabUtility.LoadPrefabContents(prefabPath);
                    if (prefabContents == null)
                        throw new InvalidOperationException("Failed to load prefab contents: " + prefabPath);

                    VerifyMaterialsAndFindFaceSmr(prefabContents, out SkinnedMeshRenderer pFaceSmr, out _, out _, out _);
                    Transform headBone = FindHeadBone(prefabContents);
                    if (pFaceSmr == null || headBone == null)
                        throw new InvalidOperationException("Missing Face SMR or Head bone inside " + prefabPath);

                    AudioSource audioSrc = headBone.GetComponent<AudioSource>();
                    if (audioSrc == null)
                        audioSrc = headBone.gameObject.AddComponent<AudioSource>();
                    audioSrc.playOnAwake = false;
                    audioSrc.loop = false;
                    audioSrc.spatialBlend = 1.0f;
                    audioSrc.rolloffMode = AudioRolloffMode.Logarithmic;
                    audioSrc.minDistance = 0.5f;
                    audioSrc.maxDistance = 12.0f;
                    audioSrc.volume = 1.0f;

                    var exprCtrl = prefabContents.GetComponent<CharacterFaceExpressionController>();
                    if (exprCtrl == null)
                        exprCtrl = prefabContents.AddComponent<CharacterFaceExpressionController>();
                    exprCtrl.faceSmr = pFaceSmr;
                    exprCtrl.voiceAudioSource = audioSrc;
                    exprCtrl.library = lib;
                    exprCtrl.headBone = headBone;
                    exprCtrl.leftEyeBone = FindChildBoneByName(prefabContents, "LeftEye");
                    exprCtrl.rightEyeBone = FindChildBoneByName(prefabContents, "RightEye");
                    exprCtrl.SetSceneMode(ExpressionSceneMode.Normal);
                    exprCtrl.SetExcitedFlag(false);
                    exprCtrl.enableAutoBlink = true;
                    exprCtrl.eyeBrowTransitionSec = 0.32f;
                    exprCtrl.expressionBlendSec = 0.22f;
                    exprCtrl.eyePitchTransitionSec = 0.32f;
                    exprCtrl.vowelReleaseSec = 0.06f;
                    exprCtrl.lipsyncMouthSuppressGain = 1.0f;
                    exprCtrl.vowelWeightScale = 1.0f;
                    exprCtrl.blinkIntervalMinSec = 2.4f;
                    exprCtrl.blinkIntervalMaxSec = 5.2f;
                    exprCtrl.blinkCloseSec = 0.065f;
                    exprCtrl.blinkHoldSec = 0.025f;
                    exprCtrl.blinkOpenSec = 0.11f;
                    exprCtrl.deterministicBlinkSeed = 0;

                    PrefabUtility.SaveAsPrefabAsset(prefabContents, prefabPath);
                    PrefabUtility.UnloadPrefabContents(prefabContents);
                    prefabContents = null;
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                    Debug.Log($"LIPSYNC_INTEGRATE_DIAG: Wired CharacterFaceExpressionController + Head AudioSource on {prefabPath}");
                }

                // 3. Verify propagation across all 3 body variant prefabs
                string[] variantPaths =
                {
                    "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100.prefab",
                    "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow0.prefab",
                    "Assets/GameCharacters/Milltina/Milltina_NoBra_Big100_Cow100_PlusXL.prefab",
                };
                int variantsPassed = 0;
                foreach (string vp in variantPaths)
                {
                    GameObject vPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(vp);
                    if (vPrefab == null)
                        throw new FileNotFoundException("Variant prefab not found: " + vp);
                    var ctrl = vPrefab.GetComponent<CharacterFaceExpressionController>();
                    VerifyMaterialsAndFindFaceSmr(vPrefab, out SkinnedMeshRenderer vFace, out int vMatsTex, out int vMatsTot, out int vErr);
                    bool vOk = ctrl != null
                        && ctrl.faceSmr != null
                        && ctrl.voiceAudioSource != null
                        && ctrl.library == lib
                        && vFace != null
                        && vFace.quality == SkinQuality.Bone4
                        && vErr == 0
                        && vMatsTex == vMatsTot;
                    Debug.Log($"LIPSYNC_INTEGRATE_VARIANT: {(vOk ? "PASS" : "FAIL")} | {Path.GetFileName(vp)} | Ctrl={(ctrl != null)} | FaceSMR={(ctrl != null && ctrl.faceSmr != null)} | Audio={(ctrl != null && ctrl.voiceAudioSource != null)} | Lib={(ctrl != null && ctrl.library != null)} | Quality={(vFace != null ? vFace.quality.ToString() : "NULL")} | Mats={vMatsTex}/{vMatsTot} Err={vErr}");
                    if (vOk) variantsPassed++;
                }

                // 4. Deterministic simulation verification on instantiated Milltina_Base.prefab
                GameObject reloadedBase = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                simRoot = (GameObject)PrefabUtility.InstantiatePrefab(reloadedBase);
                simRoot.transform.position = Vector3.zero;
                simRoot.transform.rotation = Quaternion.identity;

                var simCtrl = simRoot.GetComponent<CharacterFaceExpressionController>();
                if (simCtrl == null)
                    throw new InvalidOperationException("CharacterFaceExpressionController missing on instantiated base prefab.");
                simCtrl.deterministicBlinkSeed = 42;
                simCtrl.EnsureInitialized(forceRebuild: true);
                SkinnedMeshRenderer simFace = simCtrl.faceSmr;
                Mesh simMesh = simFace.sharedMesh;

                int idxEyeClose = simMesh.GetBlendShapeIndex("eye_close");
                int idxEyePleasure1 = simMesh.GetBlendShapeIndex("eye_pleasure_1");
                int idxEyePleasure3 = simMesh.GetBlendShapeIndex("eye_pleasure_3");
                int idxBrowTare = simMesh.GetBlendShapeIndex("brow_tare");
                int idxBrowUp = simMesh.GetBlendShapeIndex("brow_up");
                int idxBrowTsuri = simMesh.GetBlendShapeIndex("brow_tsuri");
                int idxMouthAwawa = simMesh.GetBlendShapeIndex("mouth_awawa");
                int idxMouthAnger2 = simMesh.GetBlendShapeIndex("mouth_anger_2");
                int idxPupilHeart = simMesh.GetBlendShapeIndex("pupil_shape_heart");
                int idxTearTop1 = simMesh.GetBlendShapeIndex("option_tear_top_1");
                int idxTearTop3 = simMesh.GetBlendShapeIndex("option_tear_top_3");
                int idxHeartSmall = simMesh.GetBlendShapeIndex("option_heart_small");
                int idxKasumi1 = simMesh.GetBlendShapeIndex("option_kasumi_1");
                int[] simVowelIdx = lib.vowelBlendShapeNames.Select(n => simMesh.GetBlendShapeIndex(n)).ToArray();
                int[] simNVowelIdx = lib.nSeriesVowelBlendShapeNames.Select(n => simMesh.GetBlendShapeIndex(n)).ToArray();

                const float dt = 1f / 60f;
                float GetW(int idx) => idx >= 0 ? simFace.GetBlendShapeWeight(idx) : 0f;
                float MaxVowelW() => simVowelIdx.Max(i => GetW(i));
                float SumVowelW() => simVowelIdx.Sum(i => GetW(i));
                float MaxNonAVowelW() => simVowelIdx.Skip(1).Max(i => GetW(i));
                float MaxNVowelW() => simNVowelIdx.Max(i => GetW(i));
                float SumNVowelW() => simNVowelIdx.Sum(i => GetW(i));
                const float expectedSilentA = 90f;

                // Test 1: Normal scene Idle + basic blink 01 (eye_close) + resting vowel A (90)
                simCtrl.SetSceneMode(ExpressionSceneMode.Normal);
                simCtrl.SetExcitedFlag(false);
                simCtrl.StopVoice();
                simCtrl.ResetAllManagedBlendShapes();
                simCtrl.SnapExpressionImmediate();
                simCtrl.TriggerBlinkNow();
                float idleBlinkPeakClose = 0f;
                for (int f = 0; f < 24; f++)
                {
                    simCtrl.StepSimulation(dt);
                    idleBlinkPeakClose = Mathf.Max(idleBlinkPeakClose, GetW(idxEyeClose));
                }
                float idleVowelA = GetW(simVowelIdx[0]);
                bool testIdlePass = simCtrl.ActivePresetId == CharacterVoiceExpressionLibrary.PresetDefaultIdle
                    && idleBlinkPeakClose >= 95f
                    && GetW(idxEyeClose) < 0.5f
                    && GetW(idxEyePleasure1) < 0.5f
                    && GetW(idxEyePleasure3) < 0.5f
                    && GetW(idxBrowTare) < 0.5f
                    && GetW(idxPupilHeart) < 0.5f
                    && Mathf.Abs(idleVowelA - expectedSilentA) < 0.5f
                    && MaxNonAVowelW() < 0.5f;
                Debug.Log($"LIPSYNC_INTEGRATE_TEST: Test1_NormalIdleBlink01={(testIdlePass ? "PASS" : "FAIL")} preset={simCtrl.ActivePresetId} peakEyeClose={idleBlinkPeakClose.ToString("F1", CultureInfo.InvariantCulture)} endClose={GetW(idxEyeClose).ToString("F2", CultureInfo.InvariantCulture)} silentA={idleVowelA.ToString("F1", CultureInfo.InvariantCulture)}");

                // Test 2: Normal scene speaking (normal/change/changed) -> eye_pleasure_1 + brow_tare + blink 01 crossfade + return to idle
                string[] speakingClips = { "normal_1", "change_1", "changed_1" };
                bool testSpeakingPass = true;
                float speakMaxEyeSum = 0f;
                float speakBlinkPeakClose = 0f;
                float speakBlinkMinPleasure1 = 100f;
                foreach (string cid in speakingClips)
                {
                    simCtrl.SetSceneMode(ExpressionSceneMode.Normal);
                    simCtrl.SetExcitedFlag(false);
                    simCtrl.StopVoice();
                    simCtrl.ResetAllManagedBlendShapes();
                    if (!simCtrl.StartVirtualClip(cid))
                        throw new InvalidOperationException("Failed to start virtual clip: " + cid);

                    float peakP1 = 0f, peakBrow = 0f, peakVowel = 0f, maxMouthSum = 0f, maxHeart = 0f, maxNVowel = 0f;
                    bool triggeredBlink = false;
                    int safetyFrames = 0;
                    while (simCtrl.IsSpeaking && safetyFrames < 900)
                    {
                        if (!triggeredBlink && safetyFrames == 24)
                        {
                            simCtrl.TriggerBlinkNow();
                            triggeredBlink = true;
                        }
                        simCtrl.StepSimulation(dt);
                        float p1 = GetW(idxEyePleasure1);
                        float cl = GetW(idxEyeClose);
                        peakP1 = Mathf.Max(peakP1, p1);
                        peakBrow = Mathf.Max(peakBrow, GetW(idxBrowTare));
                        peakVowel = Mathf.Max(peakVowel, MaxVowelW());
                        maxMouthSum = Mathf.Max(maxMouthSum, SumVowelW());
                        maxNVowel = Mathf.Max(maxNVowel, MaxNVowelW());
                        maxHeart = Mathf.Max(maxHeart, GetW(idxPupilHeart));
                        speakMaxEyeSum = Mathf.Max(speakMaxEyeSum, p1 + cl);
                        if (triggeredBlink && safetyFrames >= 24 && safetyFrames <= 42)
                        {
                            speakBlinkPeakClose = Mathf.Max(speakBlinkPeakClose, cl);
                            speakBlinkMinPleasure1 = Mathf.Min(speakBlinkMinPleasure1, p1);
                        }
                        safetyFrames++;
                    }
                    for (int f = 0; f < 36; f++) simCtrl.StepSimulation(dt);
                    float endP1 = GetW(idxEyePleasure1);
                    float endBrow = GetW(idxBrowTare);
                    float endVowelA = GetW(simVowelIdx[0]);
                    float endNonAVowel = MaxNonAVowelW();
                    bool clipOk = peakP1 >= 95f && peakBrow >= 95f && peakVowel >= 20f && maxMouthSum <= 100.5f && maxNVowel < 0.01f && maxHeart < 0.01f
                        && endP1 < 1.0f && endBrow < 1.0f
                        && Mathf.Abs(endVowelA - expectedSilentA) < 0.5f && endNonAVowel < 0.5f;
                    if (!clipOk) testSpeakingPass = false;
                    Debug.Log($"LIPSYNC_INTEGRATE_TEST: Test2_NormalSpeak[{cid}]={(clipOk ? "PASS" : "FAIL")} peakP1={peakP1.ToString("F1", CultureInfo.InvariantCulture)} peakBrow={peakBrow.ToString("F1", CultureInfo.InvariantCulture)} peakVowel={peakVowel.ToString("F1", CultureInfo.InvariantCulture)} maxMouthSum={maxMouthSum.ToString("F2", CultureInfo.InvariantCulture)} endP1={endP1.ToString("F2", CultureInfo.InvariantCulture)} endA={endVowelA.ToString("F1", CultureInfo.InvariantCulture)}");
                }
                bool testSpeakingCrossfadeOk = speakMaxEyeSum <= 100.1f && speakBlinkPeakClose >= 95f && speakBlinkMinPleasure1 <= 5f;
                if (!testSpeakingCrossfadeOk) testSpeakingPass = false;
                Debug.Log($"LIPSYNC_INTEGRATE_TEST: Test2_NormalBlink01Crossfade={(testSpeakingCrossfadeOk ? "PASS" : "FAIL")} maxEyeSum={speakMaxEyeSum.ToString("F2", CultureInfo.InvariantCulture)} blinkPeakClose={speakBlinkPeakClose.ToString("F1", CultureInfo.InvariantCulture)} blinkMinP1={speakBlinkMinPleasure1.ToString("F1", CultureInfo.InvariantCulture)}");

                // Test 3: Normal scene persistent ExcitedFlag ON + blink 01 crossfade + continue/outburst/climax/finish
                simCtrl.SetSceneMode(ExpressionSceneMode.Normal);
                simCtrl.StopVoice();
                simCtrl.ResetAllManagedBlendShapes();
                simCtrl.SetExcitedFlag(true);
                for (int f = 0; f < 36; f++) simCtrl.StepSimulation(dt);
                float silentP3 = GetW(idxEyePleasure3);
                float silentBrow = GetW(idxBrowTare);
                float silentHeart = GetW(idxPupilHeart);

                simCtrl.TriggerBlinkNow();
                float excMaxEyeSum = 0f, excBlinkPeakClose = 0f, excBlinkMinP3 = 100f;
                for (int f = 0; f < 24; f++)
                {
                    simCtrl.StepSimulation(dt);
                    float p3 = GetW(idxEyePleasure3);
                    float cl = GetW(idxEyeClose);
                    excMaxEyeSum = Mathf.Max(excMaxEyeSum, p3 + cl);
                    excBlinkPeakClose = Mathf.Max(excBlinkPeakClose, cl);
                    excBlinkMinP3 = Mathf.Min(excBlinkMinP3, p3);
                }
                bool silentExcitedOk = simCtrl.ActivePresetId == CharacterVoiceExpressionLibrary.PresetExcitedFlag
                    && silentP3 >= 99f && silentBrow >= 99f && silentHeart >= 99f
                    && excMaxEyeSum <= 100.1f && excBlinkPeakClose >= 95f && excBlinkMinP3 <= 5f
                    && GetW(idxEyePleasure3) >= 99f && GetW(idxPupilHeart) >= 99f;

                string[] excitedClips = { "continue_1", "outburst_1", "climax_1", "finish_1" };
                bool excitedClipsOk = true;
                foreach (string cid in excitedClips)
                {
                    if (!simCtrl.StartVirtualClip(cid))
                        throw new InvalidOperationException("Failed to start virtual clip: " + cid);
                    float peakVowel = 0f;
                    int sf = 0;
                    while (simCtrl.IsSpeaking && sf < 900)
                    {
                        simCtrl.StepSimulation(dt);
                        peakVowel = Mathf.Max(peakVowel, MaxVowelW());
                        sf++;
                    }
                    for (int f = 0; f < 24; f++) simCtrl.StepSimulation(dt);
                    bool cOk = peakVowel >= 20f && GetW(idxEyePleasure3) >= 99f && GetW(idxBrowTare) >= 99f && GetW(idxPupilHeart) >= 99f
                        && Mathf.Abs(GetW(simVowelIdx[0]) - expectedSilentA) < 0.5f && MaxNonAVowelW() < 0.5f;
                    if (!cOk) excitedClipsOk = false;
                }
                simCtrl.SetExcitedFlag(false);
                for (int f = 0; f < 40; f++) simCtrl.StepSimulation(dt);
                bool flagOffReturnOk = GetW(idxEyePleasure3) < 1.0f && GetW(idxBrowTare) < 1.0f && GetW(idxPupilHeart) < 1.0f;
                bool testExcitedPass = silentExcitedOk && excitedClipsOk && flagOffReturnOk;
                Debug.Log($"LIPSYNC_INTEGRATE_TEST: Test3_NormalExcitedBlink01={(testExcitedPass ? "PASS" : "FAIL")} silent(P3={silentP3.ToString("F1", CultureInfo.InvariantCulture)},Brow={silentBrow.ToString("F1", CultureInfo.InvariantCulture)},Heart={silentHeart.ToString("F1", CultureInfo.InvariantCulture)}) maxEyeSum={excMaxEyeSum.ToString("F2", CultureInfo.InvariantCulture)} clipsOk={excitedClipsOk} offReturn={flagOffReturnOk}");

                // Test 4: Body motion sync independence
                AnimationClip bodyClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(bodyMotionPath);
                bool testBodySyncPass = false;
                float headDispMm = 0f;
                float syncPeakVowel = 0f;
                if (bodyClip != null)
                {
                    Transform headT = FindHeadBone(simRoot);
                    simCtrl.SetSceneMode(ExpressionSceneMode.Normal);
                    simCtrl.SetExcitedFlag(false);
                    simCtrl.StartVirtualClip("normal_1");
                    bodyClip.SampleAnimation(simRoot, 0f);
                    Vector3 head0 = headT.position;
                    float peakP1Sync = 0f;
                    for (int f = 0; f < 60; f++)
                    {
                        float tBody = (f * dt) % Mathf.Max(0.1f, bodyClip.length);
                        bodyClip.SampleAnimation(simRoot, tBody);
                        simCtrl.StepSimulation(dt);
                        headDispMm = Mathf.Max(headDispMm, Vector3.Distance(headT.position, head0) * 1000f);
                        syncPeakVowel = Mathf.Max(syncPeakVowel, MaxVowelW());
                        peakP1Sync = Mathf.Max(peakP1Sync, GetW(idxEyePleasure1));
                    }
                    testBodySyncPass = headDispMm > 1.0f && syncPeakVowel >= 20f && peakP1Sync >= 95f;
                    Debug.Log($"LIPSYNC_INTEGRATE_TEST: Test4_BodySync={(testBodySyncPass ? "PASS" : "FAIL")} bodyClip={Path.GetFileName(bodyMotionPath)} headDisp={headDispMm.ToString("F1", CultureInfo.InvariantCulture)}mm peakVowel={syncPeakVowel.ToString("F1", CultureInfo.InvariantCulture)} peakP1={peakP1Sync.ToString("F1", CultureInfo.InvariantCulture)}");
                }

                // Test 5: N-Series Scene Base (Flag=OFF) -> Eye 16 + FX 06,08,29 + Blink 01 crossfade + N-series mouth vowels (01/22/08/10/14)
                // Re-instantiate clean rest pose for exact eyeball vertex displacement measurement
                UnityEngine.Object.DestroyImmediate(simRoot);
                simRoot = (GameObject)PrefabUtility.InstantiatePrefab(reloadedBase);
                simRoot.transform.position = Vector3.zero;
                simRoot.transform.rotation = Quaternion.identity;
                simCtrl = simRoot.GetComponent<CharacterFaceExpressionController>();
                simCtrl.deterministicBlinkSeed = 77;
                simCtrl.EnsureInitialized(forceRebuild: true);
                simFace = simCtrl.faceSmr;

                simCtrl.SetSceneMode(ExpressionSceneMode.NSeries);
                simCtrl.SetExcitedFlag(false);
                simCtrl.StopVoice();
                simCtrl.ResetAllManagedBlendShapes();
                for (int f = 0; f < 40; f++) simCtrl.StepSimulation(dt);

                float nBaseP3 = GetW(idxEyePleasure3);
                float nBaseBrow15 = GetW(idxBrowTare);
                float nBaseMouthAwawa = GetW(idxMouthAwawa);
                float nBaseT1 = GetW(idxTearTop1);
                float nBaseT3 = GetW(idxTearTop3);
                float nBaseHeart29 = GetW(idxPupilHeart);
                float nBaseHeart15 = GetW(idxHeartSmall);
                float nBaseKasumi24 = GetW(idxKasumi1);

                simCtrl.TriggerBlinkNow();
                float nBaseMaxEyeSum = 0f, nBasePeakClose = 0f, nBaseMinP3 = 100f;
                for (int f = 0; f < 24; f++)
                {
                    simCtrl.StepSimulation(dt);
                    float p3 = GetW(idxEyePleasure3);
                    float cl = GetW(idxEyeClose);
                    nBaseMaxEyeSum = Mathf.Max(nBaseMaxEyeSum, p3 + cl);
                    nBasePeakClose = Mathf.Max(nBasePeakClose, cl);
                    nBaseMinP3 = Mathf.Min(nBaseMinP3, p3);
                }

                // Speak n_normal_1 -> verify N-series 5 vowels animate with mouth_awawa lipsync fade (sum <= 100.5) while Normal あいうえお remain 0
                simCtrl.StartVirtualClip("n_normal_1");
                float nNormPeakNVowel = 0f, nNormMaxStdVowel = 0f, nNormMaxMouthSum = 0f;
                int nSf = 0;
                while (simCtrl.IsSpeaking && nSf < 900)
                {
                    simCtrl.StepSimulation(dt);
                    float nv = MaxNVowelW();
                    float nvSum = SumNVowelW();
                    nNormPeakNVowel = Mathf.Max(nNormPeakNVowel, nv);
                    nNormMaxStdVowel = Mathf.Max(nNormMaxStdVowel, MaxVowelW());
                    nNormMaxMouthSum = Mathf.Max(nNormMaxMouthSum, GetW(idxMouthAwawa) + nvSum);
                    nSf++;
                }
                for (int f = 0; f < 24; f++) simCtrl.StepSimulation(dt);

                bool testNBasePass = simCtrl.ActivePresetId == CharacterVoiceExpressionLibrary.PresetNBase
                    && nBaseP3 >= 99f && nBaseBrow15 >= 99f && nBaseMouthAwawa >= 99f
                    && nBaseT1 >= 99f && nBaseT3 >= 99f && nBaseHeart29 >= 99f
                    && nBaseHeart15 < 0.1f && nBaseKasumi24 < 0.1f
                    && nBaseMaxEyeSum <= 100.1f && nBasePeakClose >= 95f && nBaseMinP3 <= 5f
                    && nNormPeakNVowel >= 20f && nNormMaxStdVowel < 0.01f && nNormMaxMouthSum <= 100.5f
                    && GetW(idxMouthAwawa) >= 99f
                    && Mathf.Abs(simCtrl.CurrentEyePitchUpDeg) < 0.1f;
                Debug.Log($"LIPSYNC_INTEGRATE_TEST: Test5_NSeriesBase={(testNBasePass ? "PASS" : "FAIL")} base(P3={nBaseP3.ToString("F1", CultureInfo.InvariantCulture)},Brow15={nBaseBrow15.ToString("F1", CultureInfo.InvariantCulture)},Mouth20={nBaseMouthAwawa.ToString("F1", CultureInfo.InvariantCulture)},FX06={nBaseT1.ToString("F1", CultureInfo.InvariantCulture)},FX08={nBaseT3.ToString("F1", CultureInfo.InvariantCulture)},FX29={nBaseHeart29.ToString("F1", CultureInfo.InvariantCulture)}) maxEyeSum={nBaseMaxEyeSum.ToString("F2", CultureInfo.InvariantCulture)} maxMouthSum={nNormMaxMouthSum.ToString("F2", CultureInfo.InvariantCulture)} nVowelPeak={nNormPeakNVowel.ToString("F1", CultureInfo.InvariantCulture)}");

                // Test 6: N-Series ExcitedFlag ON (silent + n_outburst + n_climax overlay [FX24 + 30deg eye up] + n_finish)
                // Measure baseline eyeball vertices at 0 deg pitch before climax
                Mesh bakedZero = new Mesh();
                Mesh bakedUp30 = new Mesh();
                float eyeVertDeltaUpMm = 0f;
                float nClimaxPeakKasumi = 0f;
                float nClimaxPeakEyePitch = 0f;
                bool testNExcitedPass = false;
                try
                {
                    simCtrl.SetExcitedFlag(true);
                    for (int f = 0; f < 40; f++) simCtrl.StepSimulation(dt);

                    bool nExcSilentOk = simCtrl.ActivePresetId == CharacterVoiceExpressionLibrary.PresetNExcitedFlag
                        && GetW(idxEyePleasure3) >= 99f
                        && GetW(idxBrowTare) >= 99f
                        && GetW(idxBrowTsuri) < 0.5f
                        && GetW(idxMouthAwawa) >= 99f
                        && GetW(idxMouthAnger2) < 0.5f
                        && GetW(idxTearTop1) >= 99f
                        && GetW(idxTearTop3) >= 99f
                        && GetW(idxHeartSmall) >= 99f
                        && GetW(idxPupilHeart) < 0.5f
                        && GetW(idxKasumi1) < 0.5f
                        && Mathf.Abs(simCtrl.CurrentEyePitchUpDeg) < 0.1f;

                    simFace.BakeMesh(bakedZero);
                    Vector3[] vertsZero = bakedZero.vertices;

                    // Play n_climax_1 -> verify FX24 + E16=30% + Brow14(tsuri)/Brow15=0 + Mouth56(anger_2)/Mouth20=0 + synchronized S-curve Eye/Brow/Pitch (0.32s)!
                    simCtrl.StartVirtualClip("n_climax_1");
                    bool measuredAtPeak = false;
                    float climaxMinP3 = 100f;
                    float pitchAt016s = 0f;
                    float browTsuriAt016s = 0f;
                    float browTsuriAt035s = 0f;
                    float pitchAt035s = 0f;
                    float maxBrowSum = 0f;
                    float maxClimaxMouthSum = 0f;
                    float climaxPeakBrowTsuri = 0f;
                    float climaxPeakMouthAnger2 = 0f;
                    int csf = 0;
                    while (simCtrl.IsSpeaking && csf < 900)
                    {
                        simCtrl.StepSimulation(dt);
                        float b15 = GetW(idxBrowTare);
                        float bTs = GetW(idxBrowTsuri);
                        float mAw = GetW(idxMouthAwawa);
                        float mAn = GetW(idxMouthAnger2);
                        float nvSum = SumNVowelW();
                        maxBrowSum = Mathf.Max(maxBrowSum, b15 + bTs);
                        maxClimaxMouthSum = Mathf.Max(maxClimaxMouthSum, mAw + mAn + nvSum);
                        climaxPeakBrowTsuri = Mathf.Max(climaxPeakBrowTsuri, bTs);
                        climaxPeakMouthAnger2 = Mathf.Max(climaxPeakMouthAnger2, mAn);
                        nClimaxPeakKasumi = Mathf.Max(nClimaxPeakKasumi, GetW(idxKasumi1));
                        nClimaxPeakEyePitch = Mathf.Max(nClimaxPeakEyePitch, simCtrl.CurrentEyePitchUpDeg);
                        if (csf == 9)
                        {
                            browTsuriAt016s = bTs;                  // ~0.16s into 0.32s synchronized S-curve (~50%)
                            pitchAt016s = simCtrl.CurrentEyePitchUpDeg; // ~0.16s into 0.32s synchronized S-curve (~15 deg)
                        }
                        if (csf == 21)
                        {
                            browTsuriAt035s = bTs;                  // ~0.35s: brow S-curve finished (>=98%)
                            pitchAt035s = simCtrl.CurrentEyePitchUpDeg; // ~0.35s: pitch S-curve finished in lockstep (>=29.5 deg)
                        }
                        if (csf >= 24 && simCtrl.CurrentBlinkWeight01 < 0.01f) climaxMinP3 = Mathf.Min(climaxMinP3, GetW(idxEyePleasure3));
                        if (!measuredAtPeak && simCtrl.CurrentEyePitchUpDeg >= 29.5f)
                        {
                            simFace.BakeMesh(bakedUp30);
                            eyeVertDeltaUpMm = MeasureEyeBoneVertexUpwardShiftMm(simFace, bakedZero, bakedUp30, simCtrl.leftEyeBone, simCtrl.rightEyeBone, simRoot.transform.up);
                            measuredAtPeak = true;
                        }
                        csf++;
                    }
                    // After n_climax_1 finishes -> FX24, Brow14, Mouth56, 30deg pitch return to 0 while E16=100, Brow15=100, Mouth20=100!
                    for (int f = 0; f < 60; f++) simCtrl.StepSimulation(dt);
                    bool postClimaxOk = GetW(idxKasumi1) < 1.0f
                        && simCtrl.CurrentEyePitchUpDeg < 1.0f
                        && GetW(idxEyePleasure3) >= 99f
                        && GetW(idxBrowTare) >= 99f
                        && GetW(idxBrowTsuri) < 0.5f
                        && GetW(idxMouthAwawa) >= 99f
                        && GetW(idxMouthAnger2) < 0.5f
                        && GetW(idxTearTop1) >= 99f
                        && GetW(idxTearTop3) >= 99f
                        && GetW(idxHeartSmall) >= 99f
                        && GetW(idxPupilHeart) < 0.5f;

                    // Verify n_outburst_1 also applies N_ClimaxOverlay (E16=30% + Brow14 + Mouth56 + FX24 + 30deg eye up) and returns cleanly
                    simCtrl.StartVirtualClip("n_outburst_1");
                    float obPeakKasumi = 0f, obPeakPitch = 0f, obMinNonBlinkE16 = 100f, obPeakVowel = 0f, obPeakBrowTsuri = 0f, obPeakMouthAnger2 = 0f;
                    int obf = 0;
                    while (simCtrl.IsSpeaking && obf < 900)
                    {
                        simCtrl.StepSimulation(dt);
                        obPeakVowel = Mathf.Max(obPeakVowel, MaxNVowelW());
                        obPeakKasumi = Mathf.Max(obPeakKasumi, GetW(idxKasumi1));
                        obPeakPitch = Mathf.Max(obPeakPitch, simCtrl.CurrentEyePitchUpDeg);
                        obPeakBrowTsuri = Mathf.Max(obPeakBrowTsuri, GetW(idxBrowTsuri));
                        obPeakMouthAnger2 = Mathf.Max(obPeakMouthAnger2, GetW(idxMouthAnger2));
                        if (obf >= 24 && simCtrl.CurrentBlinkWeight01 < 0.01f)
                            obMinNonBlinkE16 = Mathf.Min(obMinNonBlinkE16, GetW(idxEyePleasure3));
                        obf++;
                    }
                    for (int f = 0; f < 60; f++) simCtrl.StepSimulation(dt);
                    bool outburstOverlayOk = obPeakVowel >= 20f
                        && obPeakKasumi >= 95f
                        && obPeakBrowTsuri >= 95f
                        && obPeakMouthAnger2 >= 20f
                        && obPeakPitch >= 29.5f && obPeakPitch <= 30.5f
                        && obMinNonBlinkE16 >= 29.0f && obMinNonBlinkE16 <= 31.5f
                        && GetW(idxKasumi1) < 1.0f && simCtrl.CurrentEyePitchUpDeg < 1.0f
                        && GetW(idxEyePleasure3) >= 99f && GetW(idxBrowTare) >= 99f && GetW(idxBrowTsuri) < 0.5f
                        && GetW(idxMouthAwawa) >= 99f && GetW(idxMouthAnger2) < 0.5f
                        && GetW(idxHeartSmall) >= 99f && GetW(idxPupilHeart) < 0.5f;

                    // Play n_finish_2 -> verify stays in N_ExcitedFlag (Brow15=100%, Mouth20, FX15, FX24=0, eyePitch=0)
                    bool finishClipOk = true;
                    {
                        simCtrl.StartVirtualClip("n_finish_2");
                        float pv = 0f, mk = 0f, mp = 0f, mb14 = 0f, mm56 = 0f;
                        int of = 0;
                        while (simCtrl.IsSpeaking && of < 900)
                        {
                            simCtrl.StepSimulation(dt);
                            pv = Mathf.Max(pv, MaxNVowelW());
                            mk = Mathf.Max(mk, GetW(idxKasumi1));
                            mp = Mathf.Max(mp, simCtrl.CurrentEyePitchUpDeg);
                            mb14 = Mathf.Max(mb14, GetW(idxBrowTsuri));
                            mm56 = Mathf.Max(mm56, GetW(idxMouthAnger2));
                            of++;
                        }
                        if (pv < 20f || mk > 0.5f || mp > 0.5f || mb14 > 0.5f || mm56 > 0.5f || GetW(idxBrowTare) < 99f || GetW(idxHeartSmall) < 99f || GetW(idxPupilHeart) > 0.5f)
                            finishClipOk = false;
                    }
                    bool otherNExcClipsOk = outburstOverlayOk && finishClipOk;

                    bool smoothRampOk = pitchAt016s > 6f && pitchAt016s < 25f
                        && browTsuriAt016s > 20f && browTsuriAt016s < 85f
                        && browTsuriAt035s >= 98f && pitchAt035s >= 29.5f;
                    bool browAndMouthOk = maxBrowSum <= 100.5f && maxClimaxMouthSum <= 100.5f
                        && climaxPeakBrowTsuri >= 99f && climaxPeakMouthAnger2 >= 20f;
                    bool climaxEyeOpenOk = climaxMinP3 >= 29.0f && climaxMinP3 <= 31.5f;
                    testNExcitedPass = nExcSilentOk
                        && nClimaxPeakKasumi >= 95f
                        && nClimaxPeakEyePitch >= 29.5f
                        && nClimaxPeakEyePitch <= 30.5f
                        && smoothRampOk
                        && browAndMouthOk
                        && climaxEyeOpenOk
                        && eyeVertDeltaUpMm > 1.0f
                        && postClimaxOk
                        && otherNExcClipsOk;

                    Debug.Log($"LIPSYNC_INTEGRATE_TEST: Test6_NSeriesExcitedAndClimax={(testNExcitedPass ? "PASS" : "FAIL")} silentOk={nExcSilentOk} climax(E16={climaxMinP3.ToString("F1", CultureInfo.InvariantCulture)},Brow14={climaxPeakBrowTsuri.ToString("F1", CultureInfo.InvariantCulture)},Mouth56={climaxPeakMouthAnger2.ToString("F1", CultureInfo.InvariantCulture)},FX24={nClimaxPeakKasumi.ToString("F1", CultureInfo.InvariantCulture)}) timing(brow@0.16s={browTsuriAt016s.ToString("F1", CultureInfo.InvariantCulture)}%,pitch@0.16s={pitchAt016s.ToString("F1", CultureInfo.InvariantCulture)}deg,brow@0.35s={browTsuriAt035s.ToString("F1", CultureInfo.InvariantCulture)}%,pitch@0.35s={pitchAt035s.ToString("F1", CultureInfo.InvariantCulture)}deg,peak={nClimaxPeakEyePitch.ToString("F1", CultureInfo.InvariantCulture)}deg) maxBrowSum={maxBrowSum.ToString("F2", CultureInfo.InvariantCulture)} maxMouthSum={maxClimaxMouthSum.ToString("F2", CultureInfo.InvariantCulture)} eyeUp=+{eyeVertDeltaUpMm.ToString("F2", CultureInfo.InvariantCulture)}mm postOk={postClimaxOk} outburstOk={outburstOverlayOk} finishOk={finishClipOk}");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(bakedZero);
                    UnityEngine.Object.DestroyImmediate(bakedUp30);
                }

                // Test 7: Dual-scene isolation (#1), eye base rotation drift guard & OnDisable cleanup (#2)
                bool testIsolationAndResetPass = false;
                {
                    simCtrl.StopVoice();
                    simCtrl.ResetAllManagedBlendShapes();
                    Quaternion neutralLeftEye = simCtrl.leftEyeBone != null ? simCtrl.leftEyeBone.localRotation : Quaternion.identity;
                    Quaternion neutralRightEye = simCtrl.rightEyeBone != null ? simCtrl.rightEyeBone.localRotation : Quaternion.identity;

                    simCtrl.SetSceneMode(ExpressionSceneMode.NSeries);
                    simCtrl.SetExcitedFlag(true);
                    simCtrl.SnapExpressionImmediate();
                    simCtrl.StartVirtualClip("n_climax_1");
                    for (int f = 0; f < 24; f++) simCtrl.StepSimulation(dt);

                    bool rejectedCrossToNormal = !simCtrl.StartVirtualClip("normal_1")
                        && !simCtrl.PlayCategoryRandom(VoiceCategory.Normal)
                        && simCtrl.IsSpeaking;

                    // Switch to Normal mid-climax -> must stop voice, clear vowels, reset excitedFlag, clear overlay
                    simCtrl.SetSceneMode(ExpressionSceneMode.Normal);
                    simCtrl.GetCurrentVowelWeights(out float vA, out float vI, out float vU, out float vE, out float vO);
                    bool immediateSwitchResetOk = !simCtrl.IsSpeaking && !simCtrl.ExcitedFlag
                        && (vA + vI + vU + vE + vO) < 1e-4f;
                    for (int f = 0; f < 40; f++) simCtrl.StepSimulation(dt);
                    bool normalAfterSwitchOk = simCtrl.ActivePresetId == CharacterVoiceExpressionLibrary.PresetDefaultIdle
                        && string.IsNullOrEmpty(simCtrl.ActiveOverlayPresetId)
                        && GetW(idxKasumi1) < 0.5f
                        && simCtrl.CurrentEyePitchUpDeg < 0.5f
                        && Mathf.Abs(GetW(simVowelIdx[0]) - expectedSilentA) < 0.5f
                        && MaxNonAVowelW() < 0.01f
                        && SumNVowelW() < 0.01f;

                    bool rejectedCrossToNSeries = !simCtrl.StartVirtualClip("n_climax_1");

                    // Optional resetExcitedFlag: false preserves excitedFlag across switch
                    simCtrl.SetExcitedFlag(true);
                    simCtrl.SetSceneMode(ExpressionSceneMode.NSeries, resetExcitedFlag: false);
                    bool preserveFlagOptionOk = simCtrl.ExcitedFlag;

                    // Force re-init during 30deg eye pitch -> must NOT double-rotate to 60deg
                    simCtrl.StartVirtualClip("n_climax_1");
                    for (int f = 0; f < 24; f++) simCtrl.StepSimulation(dt);
                    simCtrl.EnsureInitialized(forceRebuild: true);
                    float postReinitLeftErr = simCtrl.leftEyeBone != null ? Quaternion.Angle(neutralLeftEye, simCtrl.leftEyeBone.localRotation) : 0f;
                    float postReinitRightErr = simCtrl.rightEyeBone != null ? Quaternion.Angle(neutralRightEye, simCtrl.rightEyeBone.localRotation) : 0f;
                    simCtrl.StartVirtualClip("n_climax_1");
                    for (int f = 0; f < 24; f++) simCtrl.StepSimulation(dt);
                    float reinitPeakLeftDeg = simCtrl.leftEyeBone != null ? Quaternion.Angle(neutralLeftEye, simCtrl.leftEyeBone.localRotation) : 0f;
                    bool eyeNoDriftOk = postReinitLeftErr < 0.1f && postReinitRightErr < 0.1f
                        && reinitPeakLeftDeg >= 29.0f && reinitPeakLeftDeg <= 31.0f;

                    // Variant deactivation (OnDisable) mid-speech & 30deg pitch -> clean reset
                    // Note: In EditMode batchmode without [ExecuteAlways], SetActive(false) does not fire MonoBehaviour.OnDisable,
                    // so invoke the actual private OnDisable lifecycle hook directly when !Application.isPlaying.
                    MethodInfo onDisableMi = typeof(CharacterFaceExpressionController).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic);
                    simRoot.SetActive(false);
                    if (!Application.isPlaying && onDisableMi != null)
                        onDisableMi.Invoke(simCtrl, null);
                    float onDisableLeftErr = simCtrl.leftEyeBone != null ? Quaternion.Angle(neutralLeftEye, simCtrl.leftEyeBone.localRotation) : 0f;
                    bool onDisableResetOk = onDisableMi != null
                        && !simCtrl.IsSpeaking
                        && Mathf.Abs(simCtrl.CurrentEyePitchUpDeg) < 0.01f
                        && onDisableLeftErr < 0.1f
                        && GetW(idxKasumi1) < 0.1f
                        && GetW(idxEyePleasure3) < 0.1f
                        && SumNVowelW() < 0.1f;
                    simRoot.SetActive(true);

                    testIsolationAndResetPass = rejectedCrossToNormal
                        && immediateSwitchResetOk
                        && normalAfterSwitchOk
                        && rejectedCrossToNSeries
                        && preserveFlagOptionOk
                        && eyeNoDriftOk
                        && onDisableResetOk;
                    Debug.Log($"LIPSYNC_INTEGRATE_TEST: Test7_SceneIsolationAndEyeReset={(testIsolationAndResetPass ? "PASS" : "FAIL")} rejectN={rejectedCrossToNormal} rejectS={rejectedCrossToNSeries} switchReset={immediateSwitchResetOk && normalAfterSwitchOk} preserveOpt={preserveFlagOptionOk} eyeNoDrift={eyeNoDriftOk}(reinitErr={postReinitLeftErr.ToString("F2", CultureInfo.InvariantCulture)}deg,peak={reinitPeakLeftDeg.ToString("F1", CultureInfo.InvariantCulture)}deg) onDisableOk={onDisableResetOk}");
                }

                bool allPass = variantsPassed == variantPaths.Length
                    && normalClipCount == 27
                    && nClipCount == 14
                    && clipsWithAudio == lib.clips.Count
                    && clipsWithBaked == lib.clips.Count
                    && clipsWithCurves == lib.clips.Count
                    && testIdlePass
                    && testSpeakingPass
                    && testExcitedPass
                    && testBodySyncPass
                    && testNBasePass
                    && testNExcitedPass
                    && testIsolationAndResetPass;

                string json = "{"
                    + $"\"pass\":{(allPass ? "true" : "false")},"
                    + $"\"prefab\":\"{EscapeJson(prefabPath)}\","
                    + $"\"library\":\"{EscapeJson(libraryPath)}\","
                    + $"\"total_clips\":{lib.clips.Count},\"normal_clips\":{normalClipCount},\"n_clips\":{nClipCount},"
                    + $"\"presets\":{lib.presets.Count},\"category_rules\":{lib.categoryRules.Count},"
                    + $"\"variants_passed\":{variantsPassed},\"variants_total\":{variantPaths.Length},"
                    + $"\"test_normal_idle_blink01\":{(testIdlePass ? "true" : "false")},"
                    + $"\"test_normal_speaking_blink01\":{(testSpeakingPass ? "true" : "false")},"
                    + $"\"test_normal_excited_blink01\":{(testExcitedPass ? "true" : "false")},"
                    + $"\"test_body_sync\":{(testBodySyncPass ? "true" : "false")},"
                    + $"\"test_n_base\":{(testNBasePass ? "true" : "false")},"
                    + $"\"test_n_excited_climax\":{(testNExcitedPass ? "true" : "false")},"
                    + $"\"test_scene_isolation_and_reset\":{(testIsolationAndResetPass ? "true" : "false")},"
                    + $"\"n_climax_eye_pitch_deg\":{nClimaxPeakEyePitch.ToString("F1", CultureInfo.InvariantCulture)},"
                    + $"\"n_climax_eye_up_shift_mm\":{eyeVertDeltaUpMm.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"max_eye_sum_speaking\":{speakMaxEyeSum.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"max_eye_sum_excited\":{excMaxEyeSum.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"max_eye_sum_n_base\":{nBaseMaxEyeSum.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"mats_with_tex\":{baseMatsTex},\"mats_total\":{baseMatsTotal},\"err_shaders\":{baseErrShaders}"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);

                if (!allPass)
                    throw new InvalidOperationException("Workflow B Step 2 (Normal + NSeries) integration verification failed.");
            }
            catch (Exception ex)
            {
                Debug.LogError("LIPSYNC_INTEGRATE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
            finally
            {
                if (prefabContents != null) PrefabUtility.UnloadPrefabContents(prefabContents);
                if (simRoot != null) UnityEngine.Object.DestroyImmediate(simRoot);
            }
        }

        private static Transform FindChildBoneByName(GameObject root, string boneName)
        {
            if (root == null || string.IsNullOrEmpty(boneName)) return null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (string.Equals(t.name, boneName, StringComparison.OrdinalIgnoreCase))
                    return t;
            }
            return null;
        }

        private static float MeasureEyeBoneVertexUpwardShiftMm(
            SkinnedMeshRenderer smr, Mesh bakedZero, Mesh bakedRotated,
            Transform leftEye, Transform rightEye, Vector3 worldUp)
        {
            if (smr == null || smr.sharedMesh == null || bakedZero == null || bakedRotated == null) return 0f;

            // Check across ALL SMRs on character root whether LeftEye/RightEye actually skin any vertices
            var root = smr.transform.root;
            foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r == null || r.sharedMesh == null) continue;
                Transform[] rb = r.bones;
                int li = -1, ri = -1;
                for (int i = 0; i < rb.Length; i++)
                {
                    if (rb[i] == leftEye) li = i;
                    else if (rb[i] == rightEye) ri = i;
                }
                int vCount = 0;
                if (li >= 0 || ri >= 0)
                {
                    foreach (var bw in r.sharedMesh.boneWeights)
                    {
                        if ((bw.boneIndex0 == li && bw.weight0 > 0.01f) || (bw.boneIndex0 == ri && bw.weight0 > 0.01f) ||
                            (bw.boneIndex1 == li && bw.weight1 > 0.01f) || (bw.boneIndex1 == ri && bw.weight1 > 0.01f))
                            vCount++;
                    }
                }
                if (li >= 0 || ri >= 0 || r == smr)
                    Debug.Log($"LIPSYNC_INTEGRATE_DIAG: EyeBoneCheck SMR={r.name} leftIdx={li} rightIdx={ri} eyeSkinnedVerts={vCount}");
            }

            // Also inspect eye_look_up / vrc.looking_up / pupil_up_1 / pupil_up_2 BlendShape vertex displacements
            Mesh mesh = smr.sharedMesh;
            foreach (string bs in new[] { "vrc.looking_up", "eye_look_up", "pupil_up_1", "pupil_up_2" })
            {
                int bIdx = mesh.GetBlendShapeIndex(bs);
                if (bIdx < 0) continue;
                var dV = new Vector3[mesh.vertexCount];
                var dN = new Vector3[mesh.vertexCount];
                var dT = new Vector3[mesh.vertexCount];
                mesh.GetBlendShapeFrameVertices(bIdx, mesh.GetBlendShapeFrameCount(bIdx) - 1, dV, dN, dT);
                int nz = 0;
                float maxMm = 0f, sumY = 0f;
                for (int i = 0; i < dV.Length; i++)
                {
                    float m = dV[i].magnitude * 1000f;
                    if (m > 0.05f)
                    {
                        nz++;
                        if (m > maxMm) maxMm = m;
                        sumY += dV[i].y * 1000f;
                    }
                }
                Debug.Log($"LIPSYNC_INTEGRATE_DIAG: EyeLookBS {bs} (idx={bIdx}) nonzeroVerts={nz} maxDisp={maxMm.ToString("F2", CultureInfo.InvariantCulture)}mm meanDeltaY={(nz > 0 ? sumY / nz : 0f).ToString("F2", CultureInfo.InvariantCulture)}mm");
            }

            Transform[] bones = smr.bones;
            int leftIdx = -1, rightIdx = -1;
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == leftEye) leftIdx = i;
                else if (bones[i] == rightEye) rightIdx = i;
            }
            if (leftIdx < 0 && rightIdx < 0) return 0f;

            Vector3 charForward = smr.transform.root.forward;
            BoneWeight[] weights = smr.sharedMesh.boneWeights;
            Vector3[] v0 = bakedZero.vertices;
            Vector3[] v1 = bakedRotated.vertices;
            int count = Mathf.Min(weights.Length, Mathf.Min(v0.Length, v1.Length));
            float sumUp = 0f;
            float sumAllUp = 0f;
            float maxDispMm = 0f;
            float sumEyeW = 0f;
            int nFront = 0, nAll = 0;
            for (int i = 0; i < count; i++)
            {
                BoneWeight bw = weights[i];
                float lw = (bw.boneIndex0 == leftIdx ? bw.weight0 : 0f)
                         + (bw.boneIndex1 == leftIdx ? bw.weight1 : 0f)
                         + (bw.boneIndex2 == leftIdx ? bw.weight2 : 0f)
                         + (bw.boneIndex3 == leftIdx ? bw.weight3 : 0f);
                float rw = (bw.boneIndex0 == rightIdx ? bw.weight0 : 0f)
                         + (bw.boneIndex1 == rightIdx ? bw.weight1 : 0f)
                         + (bw.boneIndex2 == rightIdx ? bw.weight2 : 0f)
                         + (bw.boneIndex3 == rightIdx ? bw.weight3 : 0f);
                float ew = lw + rw;
                if (ew <= 0.01f) continue;

                Transform eyeT = lw >= rw ? leftEye : rightEye;
                Vector3 w0 = smr.transform.TransformPoint(v0[i]);
                Vector3 w1 = smr.transform.TransformPoint(v1[i]);
                float dispMm = Vector3.Distance(w0, w1) * 1000f;
                if (dispMm > maxDispMm) maxDispMm = dispMm;
                float dUp = Vector3.Dot(w1 - w0, worldUp) * 1000f;
                sumAllUp += dUp;
                sumEyeW += ew;
                nAll++;
                if (Vector3.Dot(w0 - eyeT.position, charForward) > 0.001f)
                {
                    sumUp += dUp;
                    nFront++;
                }
            }
            float frontMeanUpMm = nFront > 0 ? sumUp / nFront : (nAll > 0 ? sumAllUp / nAll : 0f);
            float avgW = nAll > 0 ? sumEyeW / nAll : 0f;
            Debug.Log($"LIPSYNC_INTEGRATE_DIAG: EyeFrontHemisphere allVerts={nAll} avgEyeW={avgW.ToString("F3", CultureInfo.InvariantCulture)} frontVerts={nFront} frontMeanDeltaUp={frontMeanUpMm.ToString("F2", CultureInfo.InvariantCulture)}mm allMeanDeltaUp={(nAll > 0 ? sumAllUp / nAll : 0f).ToString("F2", CultureInfo.InvariantCulture)}mm maxEyeVertDisp={maxDispMm.ToString("F2", CultureInfo.InvariantCulture)}mm leftEyeEuler={leftEye.localEulerAngles}");
            return frontMeanUpMm;
        }

        private static void PopulateVoiceExpressionLibrary(
            CharacterVoiceExpressionLibrary lib,
            SkinnedMeshRenderer faceSmr,
            string voicesFolder,
            string voicesNFolder)
        {
            lib.vowelBlendShapeNames = new[] { "あ", "い", "う", "え", "お" };
            lib.nSeriesVowelBlendShapeNames = new[] { "mouth_a_1", "mouth_unwilling_1", "mouth_u_3", "mouth_e_1", "mouth_o_2" };
            lib.defaultIdlePresetId = CharacterVoiceExpressionLibrary.PresetDefaultIdle;
            lib.excitedFlagPresetId = CharacterVoiceExpressionLibrary.PresetExcitedFlag;
            lib.nBasePresetId = CharacterVoiceExpressionLibrary.PresetNBase;
            lib.nExcitedFlagPresetId = CharacterVoiceExpressionLibrary.PresetNExcitedFlag;

            // 1. Presets (Normal scene 3 + N-series scene 3; unified Blink 01 = eye_close)
            lib.presets = new List<FacialExpressionPreset>
            {
                // --- Normal Scene Presets ---
                new FacialExpressionPreset
                {
                    presetId = CharacterVoiceExpressionLibrary.PresetDefaultIdle,
                    description = "Normal scene idle with default Mouth あ=90 + Blink 01 (eye_close)",
                    enableRandomBlink = true,
                    blinkBlendShapeName = "eye_close",
                    blinkWeight = 100f,
                    eyePitchUpDeg = 0f,
                    shapes = new List<BlendShapeWeightTarget>
                    {
                        new BlendShapeWeightTarget("あ", 90f, BlendShapeLayer.Mouth),
                    },
                },
                new FacialExpressionPreset
                {
                    presetId = CharacterVoiceExpressionLibrary.PresetSpeakingNormal,
                    description = "Normal scene speaking (normal/change/changed): Eye 14 (eye_pleasure_1) + Brow 15 (brow_tare) + default Mouth あ=90 + Blink 01 (eye_close)",
                    enableRandomBlink = true,
                    blinkBlendShapeName = "eye_close",
                    blinkWeight = 100f,
                    eyePitchUpDeg = 0f,
                    shapes = new List<BlendShapeWeightTarget>
                    {
                        new BlendShapeWeightTarget("eye_pleasure_1", 100f, BlendShapeLayer.Eye),
                        new BlendShapeWeightTarget("brow_tare", 100f, BlendShapeLayer.Brow),
                        new BlendShapeWeightTarget("あ", 90f, BlendShapeLayer.Mouth),
                    },
                },
                new FacialExpressionPreset
                {
                    presetId = CharacterVoiceExpressionLibrary.PresetExcitedFlag,
                    description = "Normal scene persistent game flag ON (continue/outburst/climax/finish phase): Eye 16 (eye_pleasure_3) + Brow 15 (brow_tare) + default Mouth あ=90 + Effect 29 (pupil_shape_heart) + Blink 01 (eye_close)",
                    enableRandomBlink = true,
                    blinkBlendShapeName = "eye_close",
                    blinkWeight = 100f,
                    eyePitchUpDeg = 0f,
                    shapes = new List<BlendShapeWeightTarget>
                    {
                        new BlendShapeWeightTarget("eye_pleasure_3", 100f, BlendShapeLayer.Eye),
                        new BlendShapeWeightTarget("brow_tare", 100f, BlendShapeLayer.Brow),
                        new BlendShapeWeightTarget("あ", 90f, BlendShapeLayer.Mouth),
                        new BlendShapeWeightTarget("pupil_shape_heart", 100f, BlendShapeLayer.Effect),
                    },
                },

                // --- N-Series Scene Presets ---
                new FacialExpressionPreset
                {
                    presetId = CharacterVoiceExpressionLibrary.PresetNBase,
                    description = "N-series scene persistent base: Eye 16 + Brow 15 (brow_tare 100%) + Mouth 20 (mouth_awawa) + FX 06/08/29 + Blink 01",
                    enableRandomBlink = true,
                    blinkBlendShapeName = "eye_close",
                    blinkWeight = 100f,
                    eyePitchUpDeg = 0f,
                    shapes = new List<BlendShapeWeightTarget>
                    {
                        new BlendShapeWeightTarget("eye_pleasure_3", 100f, BlendShapeLayer.Eye),
                        new BlendShapeWeightTarget("brow_tare", 100f, BlendShapeLayer.Brow),
                        new BlendShapeWeightTarget("mouth_awawa", 100f, BlendShapeLayer.Mouth),
                        new BlendShapeWeightTarget("option_tear_top_1", 100f, BlendShapeLayer.Effect),
                        new BlendShapeWeightTarget("option_tear_top_3", 100f, BlendShapeLayer.Effect),
                        new BlendShapeWeightTarget("pupil_shape_heart", 100f, BlendShapeLayer.Effect),
                    },
                },
                new FacialExpressionPreset
                {
                    presetId = CharacterVoiceExpressionLibrary.PresetNExcitedFlag,
                    description = "N-series scene persistent game flag ON (n_outburst/n_climax/n_finish phase): Eye 16 + Brow 15 (brow_tare 100%) + Mouth 20 (mouth_awawa) + FX 06/08/15 (FX 29 OFF) + Blink 01",
                    enableRandomBlink = true,
                    blinkBlendShapeName = "eye_close",
                    blinkWeight = 100f,
                    eyePitchUpDeg = 0f,
                    shapes = new List<BlendShapeWeightTarget>
                    {
                        new BlendShapeWeightTarget("eye_pleasure_3", 100f, BlendShapeLayer.Eye),
                        new BlendShapeWeightTarget("brow_tare", 100f, BlendShapeLayer.Brow),
                        new BlendShapeWeightTarget("mouth_awawa", 100f, BlendShapeLayer.Mouth),
                        new BlendShapeWeightTarget("option_tear_top_1", 100f, BlendShapeLayer.Effect),
                        new BlendShapeWeightTarget("option_tear_top_3", 100f, BlendShapeLayer.Effect),
                        new BlendShapeWeightTarget("option_heart_small", 100f, BlendShapeLayer.Effect),
                    },
                },
                new FacialExpressionPreset
                {
                    presetId = CharacterVoiceExpressionLibrary.PresetNClimaxOverlay,
                    description = "N-series speaking-only overlay for n_outburst/n_climax: E16=30% + Brow 14 (brow_tsuri) + Mouth 56 (mouth_anger_2) + FX 24 (option_kasumi_1) + smooth 30 deg upward eye rotation",
                    enableRandomBlink = true,
                    blinkBlendShapeName = "eye_close",
                    blinkWeight = 100f,
                    eyePitchUpDeg = 30f,
                    shapes = new List<BlendShapeWeightTarget>
                    {
                        new BlendShapeWeightTarget("eye_pleasure_3", 30f, BlendShapeLayer.Eye),
                        new BlendShapeWeightTarget("brow_tare", 0f, BlendShapeLayer.Brow),
                        new BlendShapeWeightTarget("brow_tsuri", 100f, BlendShapeLayer.Brow),
                        new BlendShapeWeightTarget("mouth_awawa", 0f, BlendShapeLayer.Mouth),
                        new BlendShapeWeightTarget("mouth_anger_2", 100f, BlendShapeLayer.Mouth),
                        new BlendShapeWeightTarget("option_kasumi_1", 100f, BlendShapeLayer.Effect),
                    },
                },
            };

            // 2. Category expression rules (all 14 categories active)
            lib.categoryRules = new List<CategoryExpressionRule>
            {
                new CategoryExpressionRule { category = VoiceCategory.Normal, speakingPresetId = CharacterVoiceExpressionLibrary.PresetSpeakingNormal, speakingOverlayPresetId = "", enabled = true },
                new CategoryExpressionRule { category = VoiceCategory.Change, speakingPresetId = CharacterVoiceExpressionLibrary.PresetSpeakingNormal, speakingOverlayPresetId = "", enabled = true },
                new CategoryExpressionRule { category = VoiceCategory.Changed, speakingPresetId = CharacterVoiceExpressionLibrary.PresetSpeakingNormal, speakingOverlayPresetId = "", enabled = true },
                new CategoryExpressionRule { category = VoiceCategory.Continue, speakingPresetId = "", speakingOverlayPresetId = "", enabled = true },
                new CategoryExpressionRule { category = VoiceCategory.Outburst, speakingPresetId = "", speakingOverlayPresetId = "", enabled = true },
                new CategoryExpressionRule { category = VoiceCategory.Climax, speakingPresetId = "", speakingOverlayPresetId = "", enabled = true },
                new CategoryExpressionRule { category = VoiceCategory.Finish, speakingPresetId = "", speakingOverlayPresetId = "", enabled = true },
                new CategoryExpressionRule { category = VoiceCategory.Idling, speakingPresetId = "", speakingOverlayPresetId = "", enabled = true },
                new CategoryExpressionRule { category = VoiceCategory.N_Normal, speakingPresetId = "", speakingOverlayPresetId = "", enabled = true },
                new CategoryExpressionRule { category = VoiceCategory.N_Change, speakingPresetId = "", speakingOverlayPresetId = "", enabled = true },
                new CategoryExpressionRule { category = VoiceCategory.N_Outburst, speakingPresetId = "", speakingOverlayPresetId = CharacterVoiceExpressionLibrary.PresetNClimaxOverlay, enabled = true },
                new CategoryExpressionRule { category = VoiceCategory.N_Climax, speakingPresetId = "", speakingOverlayPresetId = CharacterVoiceExpressionLibrary.PresetNClimaxOverlay, enabled = true },
                new CategoryExpressionRule { category = VoiceCategory.N_Finish, speakingPresetId = "", speakingOverlayPresetId = "", enabled = true },
                new CategoryExpressionRule { category = VoiceCategory.N_Idling, speakingPresetId = "", speakingOverlayPresetId = "", enabled = true },
            };

            // 3. Populate all baked voice clips from Voices/ and Voices_N/
            int[] vowelIndices = new int[5];
            for (int v = 0; v < 5; v++)
                vowelIndices[v] = faceSmr.sharedMesh.GetBlendShapeIndex(lib.vowelBlendShapeNames[v]);

            var entries = new List<VoiceClipEntry>();
            string[] folders = { voicesFolder, voicesNFolder };
            foreach (string folder in folders)
            {
                if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder))
                    continue;
                string[] animGuids = AssetDatabase.FindAssets("t:AnimationClip", new[] { folder });
                var animPaths = animGuids.Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p, StringComparer.Ordinal).ToList();
                foreach (string animPath in animPaths)
                {
                    AnimationClip anim = AssetDatabase.LoadAssetAtPath<AnimationClip>(animPath);
                    if (anim == null) continue;
                    string clipId = Path.GetFileNameWithoutExtension(animPath);
                    string dir = Path.GetDirectoryName(animPath).Replace('\\', '/');
                    AudioClip audio = AssetDatabase.LoadAssetAtPath<AudioClip>($"{dir}/{clipId}.wav");
                    BakedData baked = AssetDatabase.LoadAssetAtPath<BakedData>($"{dir}/{clipId}_BakedData.asset");

                    CharacterVoiceExpressionLibrary.TryParseCategoryFromClipId(clipId, out VoiceCategory cat, out bool isN);
                    AnimationCurve[] curves = ExtractVowelCurves(anim, faceSmr, vowelIndices);

                    entries.Add(new VoiceClipEntry
                    {
                        clipId = clipId,
                        category = cat,
                        isNSeries = isN,
                        audioClip = audio,
                        bakedData = baked,
                        durationSec = audio != null ? Mathf.Max(anim.length, audio.length) : anim.length,
                        curveA = CloneCurve(curves[0]),
                        curveI = CloneCurve(curves[1]),
                        curveU = CloneCurve(curves[2]),
                        curveE = CloneCurve(curves[3]),
                        curveO = CloneCurve(curves[4]),
                    });
                }
            }

            entries.Sort((a, b) =>
            {
                int nCmp = (a.isNSeries ? 1 : 0).CompareTo(b.isNSeries ? 1 : 0);
                if (nCmp != 0) return nCmp;
                int catCmp = ((int)a.category).CompareTo((int)b.category);
                if (catCmp != 0) return catCmp;
                return CharacterVoiceExpressionLibrary.CompareClipIdsNumericOrder(a.clipId, b.clipId);
            });
            lib.clips = entries;
        }

        private static AnimationCurve CloneCurve(AnimationCurve src)
        {
            if (src == null || src.length == 0) return new AnimationCurve();
            return new AnimationCurve(src.keys);
        }

        // ------------------------------------------------------------------
        // 5. Workflow B Step 2 Preview: Body Motion + Lipsync + Expression +
        //    Blink (4-Segment Showcase with Synchronized Audio, 2x1 Layout)
        // ------------------------------------------------------------------
        public static void RecordFaceExpressionSyncPreviewBatch()
        {
            GameObject camGo = null;
            RenderTexture rt = null;
            Texture2D tileTex = null;
            Texture2D composedTex = null;
            List<(Material mat, Shader origSh, int origQ)> swappedMats = null;
            FaceAlphaBatchOverride faceAlphaOverride = null;
            var origForceRecalc = new List<(SkinnedMeshRenderer smr, bool force, bool offscreen)>();
            string tempAudioWav = "";

            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));

                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string sceneModeArg = GetArg(args, "-sceneMode", "normal");
                bool isNSeries = string.Equals(sceneModeArg, "nseries", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(sceneModeArg, "n", StringComparison.OrdinalIgnoreCase);
                string outputMp4Arg = GetArg(args, "-outputMp4",
                    isNSeries ? "work_unity/previews/workflow_b_step2_nseries_sync_v01.mp4"
                              : "work_unity/previews/workflow_b_step2_expression_sync_v01.mp4");
                string bodyMotionPath = GetArg(args, "-bodyMotionClip", DefaultSyncMotionClipPath);
                string normalClipId = GetArg(args, "-normalClip", isNSeries ? "n_normal_1" : "normal_1");
                string excitedClipId = GetArg(args, "-excitedClip", isNSeries ? "n_climax_1" : "climax_1");
                string extraClipId = GetArg(args, "-extraClip", "n_finish_2");
                int fps = int.Parse(GetArg(args, "-fps", "30"), CultureInfo.InvariantCulture);
                int tileW = int.Parse(GetArg(args, "-tileW", "512"), CultureInfo.InvariantCulture);
                int tileH = int.Parse(GetArg(args, "-tileH", "540"), CultureInfo.InvariantCulture);
                int topPad = 44;
                int crf = int.Parse(GetArg(args, "-crf", "22"), CultureInfo.InvariantCulture);
                int maxVideoKbps = int.Parse(GetArg(args, "-maxVideoKbps", "1400"), CultureInfo.InvariantCulture);
                int audioKbps = int.Parse(GetArg(args, "-audioKbps", "96"), CultureInfo.InvariantCulture);
                string ffmpegPath = GetArg(args, "-ffmpegPath", DefaultFfmpegPath);

                if (!File.Exists(ffmpegPath))
                    throw new FileNotFoundException("ffmpeg not found: " + ffmpegPath);

                string outputMp4Abs = Path.IsPathRooted(outputMp4Arg)
                    ? outputMp4Arg
                    : Path.GetFullPath(Path.Combine(projectRoot, outputMp4Arg));
                Directory.CreateDirectory(Path.GetDirectoryName(outputMp4Abs));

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

                // Disable Animator / harnesses so SampleAnimation + CharacterFaceExpressionController drive deterministically
                foreach (var anim in targetRoot.GetComponentsInChildren<Animator>(true)) anim.enabled = false;
                foreach (var mb in targetRoot.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null || mb is CharacterFaceExpressionController) continue;
                    string tn = mb.GetType().Name;
                    if (tn.Contains("Controller") || tn.Contains("Harness") || tn.Contains("Rig") || tn.Contains("Bridge"))
                        mb.enabled = false;
                }

                var exprCtrl = targetRoot.GetComponent<CharacterFaceExpressionController>();
                if (exprCtrl == null || exprCtrl.library == null)
                    throw new InvalidOperationException("CharacterFaceExpressionController / library not wired on scene character (run IntegrateLipsyncAndExpressionBatch first).");

                VoiceClipEntry normalEntry = exprCtrl.library.FindClip(normalClipId);
                VoiceClipEntry excitedEntry = exprCtrl.library.FindClip(excitedClipId);
                VoiceClipEntry extraEntry = isNSeries ? exprCtrl.library.FindClip(extraClipId) : null;
                if (normalEntry == null || excitedEntry == null || (isNSeries && extraEntry == null))
                    throw new InvalidOperationException($"Voice clip not found in library: normal={normalClipId}, excited={excitedClipId}, extra={extraClipId}");

                AnimationClip bodyClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(bodyMotionPath);
                if (bodyClip == null)
                    throw new FileNotFoundException("Body motion clip not found: " + bodyMotionPath);

                var smrs = targetRoot.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                VerifyMaterialsAndFindFaceSmr(targetRoot, out SkinnedMeshRenderer faceSmr, out int matsWithTex, out int matsTotal, out int errShaders);
                if (errShaders > 0 || matsWithTex < matsTotal)
                    throw new InvalidOperationException($"Material gate failed: MatsWithTex={matsWithTex}/{matsTotal} ErrShaders={errShaders}");

                // Replace Milltina_Face_Alpha with true-alpha URP Unlit Transparent in memory so tears/heart/kasumi
                // render with smooth alpha blending (avoiding lts_trans.shader RTX 50-series TDR AND Cutout solid artifacts)
                faceAlphaOverride = SwapFaceAlphaToUrpTransparentForBatchmode(faceSmr);
                swappedMats = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(smrs);
                foreach (var smr in smrs)
                {
                    origForceRecalc.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                }

                Transform headBone = FindHeadBone(targetRoot);
                if (headBone == null) throw new InvalidOperationException("Head bone not found on " + targetRoot.name);

                // 4-Segment Timeline (exact frame counts + synced 44.1kHz mono WAV track)
                // Normal mode:
                //   Seg 1: Idle (Flag=OFF, silent) + blink 01
                //   Seg 2: Normal speaking (Flag=OFF, normal_1) + blink 01 + return to idle tail
                //   Seg 3: Excited Flag ON silent + blink 01
                //   Seg 4: Excited Flag ON speaking (climax_1) + blink 01 + persistent excited tail
                // NSeries mode:
                //   Seg 1: N_Base (Flag=OFF, n_normal_1: E16+FX06+08+29 + Blink 01 + N-vowels 01/22/08/10/14) + tail
                //   Seg 2: N_ExcitedFlag SILENT (Flag=ON: E16+FX06+08+15, FX29 OFF + Blink 01)
                //   Seg 3: N_ExcitedFlag + n_climax_1 speaking (FX24 + 30deg Eye Up) + post-climax return tail
                //   Seg 4: N_ExcitedFlag + n_finish_2 speaking (FX24 OFF, 0deg Eye, FX15 persists) + tail
                const int sampleRate = 44100;
                int seg1Frames, seg2SpeakFrames, seg2TailFrames, seg3Frames, seg3TailFrames, seg4SpeakFrames, seg4TailFrames;
                int seg2Start, seg3Start, seg4Start, totalFrames;

                if (!isNSeries)
                {
                    seg1Frames = Mathf.RoundToInt(1.6f * fps);
                    seg2SpeakFrames = Mathf.Max(1, Mathf.CeilToInt(normalEntry.durationSec * fps));
                    seg2TailFrames = Mathf.RoundToInt(0.9f * fps);
                    seg3Frames = Mathf.RoundToInt(2.0f * fps);
                    seg3TailFrames = 0;
                    seg4SpeakFrames = Mathf.Max(1, Mathf.CeilToInt(excitedEntry.durationSec * fps));
                    seg4TailFrames = Mathf.RoundToInt(1.0f * fps);

                    seg2Start = seg1Frames;
                    seg3Start = seg2Start + seg2SpeakFrames + seg2TailFrames;
                    seg4Start = seg3Start + seg3Frames;
                    totalFrames = seg4Start + seg4SpeakFrames + seg4TailFrames;
                }
                else
                {
                    seg1Frames = Mathf.Max(1, Mathf.CeilToInt(normalEntry.durationSec * fps));
                    seg2TailFrames = Mathf.RoundToInt(0.6f * fps);
                    seg2SpeakFrames = 0;
                    seg3Frames = Mathf.Max(1, Mathf.CeilToInt(excitedEntry.durationSec * fps));
                    seg3TailFrames = Mathf.RoundToInt(0.9f * fps);
                    seg4SpeakFrames = Mathf.Max(1, Mathf.CeilToInt(extraEntry.durationSec * fps));
                    seg4TailFrames = Mathf.RoundToInt(0.9f * fps);
                    int seg2SilentFrames = Mathf.RoundToInt(2.0f * fps);

                    seg2Start = seg1Frames + seg2TailFrames;
                    seg3Start = seg2Start + seg2SilentFrames;
                    seg4Start = seg3Start + seg3Frames + seg3TailFrames;
                    totalFrames = seg4Start + seg4SpeakFrames + seg4TailFrames;
                }

                // Build exact frame-aligned mono WAV track
                var audioSamples = new List<float>(Mathf.CeilToInt((float)totalFrames / fps * sampleRate) + sampleRate);
                void AppendSilenceFrames(int count)
                {
                    int n = Mathf.RoundToInt((float)count / fps * sampleRate);
                    for (int i = 0; i < n; i++) audioSamples.Add(0f);
                }
                void AppendClipAudio(AudioClip ac, int frameCount)
                {
                    int targetSamples = Mathf.RoundToInt((float)frameCount / fps * sampleRate);
                    if (ac == null) { for (int i = 0; i < targetSamples; i++) audioSamples.Add(0f); return; }
                    ac.LoadAudioData();
                    float[] data = new float[ac.samples * ac.channels];
                    ac.GetData(data, 0);
                    int srcFrames = ac.samples;
                    for (int i = 0; i < targetSamples; i++)
                    {
                        float srcPos = (float)i * ac.frequency / sampleRate;
                        int sIdx = (int)srcPos;
                        if (sIdx >= 0 && sIdx < srcFrames)
                        {
                            float sum = 0f;
                            for (int ch = 0; ch < ac.channels; ch++) sum += data[sIdx * ac.channels + ch];
                            audioSamples.Add(sum / ac.channels);
                        }
                        else audioSamples.Add(0f);
                    }
                }

                if (!isNSeries)
                {
                    AppendSilenceFrames(seg1Frames);
                    AppendClipAudio(normalEntry.audioClip, seg2SpeakFrames);
                    AppendSilenceFrames(seg2TailFrames);
                    AppendSilenceFrames(seg3Frames);
                    AppendClipAudio(excitedEntry.audioClip, seg4SpeakFrames);
                    AppendSilenceFrames(seg4TailFrames);
                }
                else
                {
                    AppendClipAudio(normalEntry.audioClip, seg1Frames);
                    AppendSilenceFrames(seg2TailFrames);
                    AppendSilenceFrames(seg3Start - seg2Start);
                    AppendClipAudio(excitedEntry.audioClip, seg3Frames);
                    AppendSilenceFrames(seg3TailFrames);
                    AppendClipAudio(extraEntry.audioClip, seg4SpeakFrames);
                    AppendSilenceFrames(seg4TailFrames);
                }

                tempAudioWav = Path.Combine(Path.GetTempPath(), "lipsync_step2_sync_" + Guid.NewGuid().ToString("N") + ".wav");
                WriteMono16BitWav(tempAudioWav, audioSamples, sampleRate);

                // Setup capture camera & progressive GPU warm-up
                camGo = new GameObject("FaceExprSyncCamera");
                var cam = camGo.AddComponent<Camera>();
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 20f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.17f, 0.21f, 1f);

                rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32);
                rt.antiAliasing = 2;
                rt.Create();
                cam.targetTexture = rt;
                tileTex = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);

                int outW = tileW * 2;
                int outH = tileH + topPad;
                composedTex = new Texture2D(outW, outH, TextureFormat.RGB24, false);

                bodyClip.SampleAnimation(targetRoot, 0f);
                Vector3 charForward = targetRoot.transform.forward;
                Vector3 charRight = targetRoot.transform.right;
                Vector3 initFaceFocus = headBone.position + Vector3.up * 0.025f;
                cam.fieldOfView = 25f;
                PositionCamera(cam, initFaceFocus, charForward, charRight, 0f, 3f, 0.44f);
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

                // Reset expression controller deterministically
                exprCtrl.deterministicBlinkSeed = 101;
                exprCtrl.EnsureInitialized(forceRebuild: true);
                exprCtrl.enableAutoBlink = true;
                exprCtrl.blinkIntervalMinSec = 99f;
                exprCtrl.blinkIntervalMaxSec = 99f;
                exprCtrl.SetSceneMode(isNSeries ? ExpressionSceneMode.NSeries : ExpressionSceneMode.Normal);
                exprCtrl.SetExcitedFlag(false);
                exprCtrl.StopVoice();
                exprCtrl.ResetAllManagedBlendShapes();
                exprCtrl.SnapExpressionImmediate();

                int blink1Frame = isNSeries
                    ? Mathf.RoundToInt(Mathf.Min(1.2f, normalEntry.durationSec * 0.45f) * fps)
                    : Mathf.RoundToInt(0.65f * fps);
                int blink2Frame = isNSeries
                    ? seg2Start + Mathf.RoundToInt(0.95f * fps)
                    : seg2Start + Mathf.RoundToInt(Mathf.Min(1.0f, normalEntry.durationSec * 0.5f) * fps);
                int blink3Frame = isNSeries
                    ? seg3Start + Mathf.RoundToInt(Mathf.Min(1.5f, excitedEntry.durationSec * 0.45f) * fps)
                    : seg3Start + Mathf.RoundToInt(0.95f * fps);
                int blink4Frame = isNSeries
                    ? seg4Start + Mathf.RoundToInt(Mathf.Min(1.2f, extraEntry.durationSec * 0.45f) * fps)
                    : seg4Start + Mathf.RoundToInt(Mathf.Min(1.1f, excitedEntry.durationSec * 0.45f) * fps);

                Color32 bgHeader = new Color32(20, 22, 28, 255);
                Color32[] headerFill = Enumerable.Repeat(bgHeader, outW * topPad).ToArray();
                Color32[] dividerCol = Enumerable.Repeat(new Color32(180, 185, 200, 255), 2 * tileH).ToArray();
                Color32[] vowelColors =
                {
                    new Color32(255, 96, 96, 255),
                    new Color32(255, 200, 72, 255),
                    new Color32(88, 208, 136, 255),
                    new Color32(88, 176, 255, 255),
                    new Color32(204, 120, 255, 255),
                };

                string ffArgs = $"-y -f rawvideo -pix_fmt rgb24 -s {outW}x{outH} -r {fps} -i - -i \"{tempAudioWav}\" "
                    + $"-vf \"vflip\" -c:v libx264 -preset medium -crf {crf} -maxrate {maxVideoKbps}k -bufsize {maxVideoKbps * 2}k -pix_fmt yuv420p "
                    + $"-c:a aac -b:a {audioKbps}k -ac 1 -ar {sampleRate} -shortest -movflags +faststart \"{outputMp4Abs}\"";

                var psi = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    Arguments = ffArgs,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };

                int outOfFrameFrames = 0;
                float dt = 1f / fps;
                using (var proc = Process.Start(psi))
                {
                    var errSb = new StringBuilder();
                    proc.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (errSb) errSb.AppendLine(e.Data); };
                    proc.BeginErrorReadLine();
                    Stream stdin = proc.StandardInput.BaseStream;

                    for (int f = 0; f < totalFrames; f++)
                    {
                        // State transitions on exact frame boundaries
                        if (!isNSeries)
                        {
                            if (f == seg2Start)
                            {
                                exprCtrl.SetExcitedFlag(false);
                                exprCtrl.StartVirtualClip(normalClipId);
                            }
                            else if (f == seg3Start)
                            {
                                exprCtrl.StopVoice();
                                exprCtrl.SetExcitedFlag(true);
                            }
                            else if (f == seg4Start)
                            {
                                exprCtrl.SetExcitedFlag(true);
                                exprCtrl.StartVirtualClip(excitedClipId);
                            }
                        }
                        else
                        {
                            if (f == 0)
                            {
                                exprCtrl.SetExcitedFlag(false);
                                exprCtrl.StartVirtualClip(normalClipId);
                            }
                            else if (f == seg2Start)
                            {
                                exprCtrl.StopVoice();
                                exprCtrl.SetExcitedFlag(true);
                            }
                            else if (f == seg3Start)
                            {
                                exprCtrl.SetExcitedFlag(true);
                                exprCtrl.StartVirtualClip(excitedClipId);
                            }
                            else if (f == seg4Start)
                            {
                                exprCtrl.SetExcitedFlag(true);
                                exprCtrl.StartVirtualClip(extraClipId);
                            }
                        }

                        // Showcase blinks (eye_close 01 in all segments)
                        if (f == blink1Frame || f == blink2Frame || f == blink3Frame || f == blink4Frame)
                            exprCtrl.TriggerBlinkNow();

                        // Sample looping body motion + step facial expression/lipsync/blink in sync
                        float tBody = (f * dt) % Mathf.Max(0.1f, bodyClip.length);
                        bodyClip.SampleAnimation(targetRoot, tBody);
                        exprCtrl.StepSimulation(dt);

                        // Left tile: Front tight face close-up tracking headBone smoothly
                        Vector3 faceFocus = headBone.position + Vector3.up * 0.024f;
                        cam.fieldOfView = 25f;
                        PositionCamera(cam, faceFocus, charForward, charRight, 0f, 3f, 0.44f);
                        cam.Render();
                        RenderTexture.active = rt;
                        tileTex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                        RenderTexture.active = null;
                        Color32[] leftPx = tileTex.GetPixels32();

                        Vector3 vpFront = cam.WorldToViewportPoint(faceFocus);
                        if (vpFront.z <= 0f || vpFront.x < 0.1f || vpFront.x > 0.9f || vpFront.y < 0.1f || vpFront.y > 0.9f)
                            outOfFrameFrames++;

                        // Right tile: 3/4 upper body + face showing body motion + face expression sync
                        Vector3 upperFocus = headBone.position - Vector3.up * 0.11f;
                        cam.fieldOfView = 28f;
                        PositionCamera(cam, upperFocus, charForward, charRight, 28f, 6f, 0.96f);
                        cam.Render();
                        RenderTexture.active = rt;
                        tileTex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0, false);
                        RenderTexture.active = null;
                        Color32[] rightPx = tileTex.GetPixels32();

                        // Compose frame
                        composedTex.SetPixels32(0, 0, tileW, tileH, leftPx);
                        composedTex.SetPixels32(tileW, 0, tileW, tileH, rightPx);
                        composedTex.SetPixels32(tileW - 1, 0, 2, tileH, dividerCol);
                        composedTex.SetPixels32(0, tileH, outW, topPad, headerFill);

                        string segTag;
                        Color32 badgeCol;
                        if (!isNSeries)
                        {
                            if (f < seg2Start)
                            {
                                segTag = "[1/4] FLAG=OFF IDLE (BLINK 01)";
                                badgeCol = new Color32(180, 210, 255, 255);
                            }
                            else if (f < seg3Start)
                            {
                                segTag = exprCtrl.IsSpeaking
                                    ? $"[2/4] FLAG=OFF SPEAK {normalClipId.ToUpperInvariant()} (E14+B15)"
                                    : "[2/4] FLAG=OFF RETURN IDLE";
                                badgeCol = new Color32(150, 245, 190, 255);
                            }
                            else if (f < seg4Start)
                            {
                                segTag = "[3/4] FLAG=ON SILENT (E16+B15+FX29 / BLINK 01)";
                                badgeCol = new Color32(255, 175, 215, 255);
                            }
                            else
                            {
                                segTag = exprCtrl.IsSpeaking
                                    ? $"[4/4] FLAG=ON SPEAK {excitedClipId.ToUpperInvariant()} (E16+B15+FX29)"
                                    : "[4/4] FLAG=ON PERSIST AFTER SPEECH";
                                badgeCol = new Color32(255, 145, 195, 255);
                            }
                        }
                        else
                        {
                            if (f < seg2Start)
                            {
                                segTag = $"[1/4] N-BASE {normalClipId.ToUpperInvariant()} (E16+B15+M20+FX06/08/29)";
                                badgeCol = new Color32(170, 220, 255, 255);
                            }
                            else if (f < seg3Start)
                            {
                                segTag = "[2/4] N-FLAG=ON SILENT (B15+M20+FX15 / FX29 OFF)";
                                badgeCol = new Color32(255, 185, 220, 255);
                            }
                            else if (f < seg4Start)
                            {
                                segTag = exprCtrl.IsSpeaking
                                    ? $"[3/4] N-CLIMAX {excitedClipId.ToUpperInvariant()} (E16=30+B14+M56+FX24+UP30)"
                                    : "[3/4] N-CLIMAX END (B15+M20+E16=100 / EYE 0)";
                                badgeCol = new Color32(255, 130, 180, 255);
                            }
                            else
                            {
                                segTag = exprCtrl.IsSpeaking
                                    ? $"[4/4] N-FLAG=ON {extraClipId.ToUpperInvariant()} (B15+M20+FX15)"
                                    : "[4/4] N-FLAG=ON PERSIST (B15+M20+FX15)";
                                badgeCol = new Color32(255, 170, 205, 255);
                            }
                        }
                        DrawPixelTextTopDown(composedTex, 10, 15, 2, segTag, badgeCol);

                        // Live vowel bars on right side of header
                        exprCtrl.GetCurrentVowelWeights(out float va, out float vi, out float vu, out float ve, out float vo);
                        float[] vw = { va, vi, vu, ve, vo };
                        int barBaseX = outW - 235;
                        int barSlotW = 42;
                        for (int v = 0; v < 5; v++)
                        {
                            float w01 = Mathf.Clamp01(vw[v] / 100f);
                            int bx = barBaseX + v * (barSlotW + 4);
                            FillRect(composedTex, bx, tileH + 12, barSlotW, 20, new Color32(48, 52, 66, 255));
                            int fillW = Mathf.RoundToInt(w01 * (barSlotW - 4));
                            if (fillW > 0)
                                FillRect(composedTex, bx + 2, tileH + 14, fillW, 16, vowelColors[v]);
                            DrawPixelTextTopDown(composedTex, bx + 4, 17, 1, JapaneseVowelMap[v].label, new Color32(255, 255, 255, 255));
                        }

                        byte[] rawBytes = composedTex.GetRawTextureData();
                        stdin.Write(rawBytes, 0, rawBytes.Length);
                    }

                    stdin.Flush();
                    stdin.Close();
                    proc.WaitForExit();
                    if (proc.ExitCode != 0)
                        throw new InvalidOperationException($"ffmpeg encode failed (exit {proc.ExitCode}): {errSb}");
                }

                long fileBytes = new FileInfo(outputMp4Abs).Length;
                float durSec = (float)totalFrames / fps;
                Debug.Log($"LIPSYNC_SYNC_PREVIEW_DIAG: Output={outputMp4Arg} {outW}x{outH} {fps}fps Frames={totalFrames} Dur={durSec.ToString("F2", CultureInfo.InvariantCulture)}s Size={fileBytes}B ({(fileBytes / 1048576f).ToString("F2", CultureInfo.InvariantCulture)}MB) OutOfFrame={outOfFrameFrames} Blinks={exprCtrl.BlinkCount}");

                string json = "{"
                    + $"\"mp4\":\"{EscapeJson(outputMp4Arg.Replace('\\', '/'))}\","
                    + $"\"width\":{outW},\"height\":{outH},\"fps\":{fps},\"frames\":{totalFrames},"
                    + $"\"duration_sec\":{durSec.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"file_size_bytes\":{fileBytes},\"audio_muxed\":true,"
                    + $"\"out_of_frame_frames\":{outOfFrameFrames},\"blinks\":{exprCtrl.BlinkCount},"
                    + $"\"mats_with_tex\":{matsWithTex},\"mats_total\":{matsTotal},\"err_shaders\":{errShaders}"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);

                if (outOfFrameFrames > 0)
                    throw new InvalidOperationException($"Framing gate failed: outOfFrameFrames={outOfFrameFrames}");
            }
            catch (Exception ex)
            {
                Debug.LogError("LIPSYNC_SYNC_PREVIEW_ERROR: " + ex);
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
                RestoreFaceAlphaOverride(faceAlphaOverride);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (rt != null)
                {
                    if (RenderTexture.active == rt) RenderTexture.active = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (tileTex != null) UnityEngine.Object.DestroyImmediate(tileTex);
                if (composedTex != null) UnityEngine.Object.DestroyImmediate(composedTex);
                if (!string.IsNullOrEmpty(tempAudioWav) && File.Exists(tempAudioWav))
                {
                    try { File.Delete(tempAudioWav); } catch { }
                }
            }
        }

        private class FaceAlphaBatchOverride
        {
            public SkinnedMeshRenderer smr;
            public Material[] originalMaterials;
            public Material tempMat;
            public Texture2D tempTex;
        }

        /// <summary>
        /// Replaces Milltina_Face_Alpha on the SMR with an in-memory URP Unlit Transparent material
        /// combining _MainTex RGB + _AlphaMask R as alpha. Avoids both lts_trans.shader RTX 50-series TDR
        /// AND lilToonCutout solid-block artifacts on semi-transparent tears/heart/kasumi overlays.
        /// </summary>
        private static FaceAlphaBatchOverride SwapFaceAlphaToUrpTransparentForBatchmode(SkinnedMeshRenderer faceSmr)
        {
            if (faceSmr == null) return null;
            Material[] mats = faceSmr.sharedMaterials;
            int alphaSlot = -1;
            Material srcMat = null;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] != null && mats[i].name.IndexOf("Face_Alpha", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    alphaSlot = i;
                    srcMat = mats[i];
                    break;
                }
            }
            if (alphaSlot < 0 || srcMat == null) return null;

            Shader urpUnlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (urpUnlit == null) return null;

            Texture mainTex = srcMat.HasProperty("_MainTex") ? srcMat.GetTexture("_MainTex") : null;
            Texture maskTex = srcMat.HasProperty("_AlphaMask") ? srcMat.GetTexture("_AlphaMask") : null;
            if (mainTex == null || maskTex == null) return null;

            const int size = 1024;
            RenderTexture tmpRt = new RenderTexture(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            tmpRt.Create();
            Texture2D mainCpu = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Texture2D maskCpu = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Texture2D combined = new Texture2D(size, size, TextureFormat.RGBA32, false);
            RenderTexture prev = RenderTexture.active;
            try
            {
                Graphics.Blit(mainTex, tmpRt);
                RenderTexture.active = tmpRt;
                mainCpu.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);

                Graphics.Blit(maskTex, tmpRt);
                RenderTexture.active = tmpRt;
                maskCpu.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);

                Color32[] rgbPx = mainCpu.GetPixels32();
                Color32[] mPx = maskCpu.GetPixels32();
                for (int i = 0; i < rgbPx.Length; i++)
                    rgbPx[i].a = mPx[i].r;

                combined.SetPixels32(rgbPx);
                combined.Apply(false, false);
            }
            finally
            {
                RenderTexture.active = prev;
                tmpRt.Release();
                UnityEngine.Object.DestroyImmediate(tmpRt);
                UnityEngine.Object.DestroyImmediate(mainCpu);
                UnityEngine.Object.DestroyImmediate(maskCpu);
            }

            Material tempMat = new Material(urpUnlit);
            tempMat.name = "Milltina_Face_Alpha_BatchUrpTrans";
            tempMat.SetTexture("_BaseMap", combined);
            tempMat.SetColor("_BaseColor", Color.white);
            tempMat.SetFloat("_Surface", 1f); // Transparent
            tempMat.SetFloat("_Blend", 0f);   // Alpha
            tempMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            tempMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            tempMat.SetFloat("_ZWrite", 0f);
            tempMat.SetFloat("_Cull", 0f);    // Double-sided (matches lilToon face alpha)
            tempMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            tempMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

            Material[] origCopy = (Material[])mats.Clone();
            Material[] newMats = (Material[])mats.Clone();
            newMats[alphaSlot] = tempMat;
            faceSmr.sharedMaterials = newMats;

            return new FaceAlphaBatchOverride
            {
                smr = faceSmr,
                originalMaterials = origCopy,
                tempMat = tempMat,
                tempTex = combined,
            };
        }

        private static void RestoreFaceAlphaOverride(FaceAlphaBatchOverride ov)
        {
            if (ov == null) return;
            if (ov.smr != null && ov.originalMaterials != null)
                ov.smr.sharedMaterials = ov.originalMaterials;
            if (ov.tempMat != null) UnityEngine.Object.DestroyImmediate(ov.tempMat);
            if (ov.tempTex != null) UnityEngine.Object.DestroyImmediate(ov.tempTex);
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
            out float origMeanDb, out float origPeakDb, out float appliedGainDb, out float outPeakDb,
            string ffmpegPath = DefaultFfmpegPath)
        {
            string resolvedFfmpeg = string.IsNullOrWhiteSpace(ffmpegPath) ? DefaultFfmpegPath : ffmpegPath;
            if (!File.Exists(resolvedFfmpeg))
                throw new FileNotFoundException("ffmpeg not found: " + resolvedFfmpeg);

            Directory.CreateDirectory(Path.GetDirectoryName(dstWavAbs));

            // Pass 1: Measure original loudness via volumedetect
            RunProcess(resolvedFfmpeg, $"-hide_banner -i \"{srcAbs}\" -af \"volumedetect\" -f null -", out _, out string vdErr);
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
            RunProcess(resolvedFfmpeg, $"-y -hide_banner -i \"{srcAbs}\" {af}-ac 1 -ar 44100 -c:a pcm_s16le \"{dstWavAbs}\"", out _, out _);

            // Confirm output peak
            RunProcess(resolvedFfmpeg, $"-hide_banner -i \"{dstWavAbs}\" -af \"volumedetect\" -f null -", out _, out string outErr);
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

        internal static void FillRect(Texture2D tex, int x, int y, int w, int h, Color32 col)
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
