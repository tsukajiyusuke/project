using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using VRGame.SoftBody;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Reusable, parameterized Unity Editor tool for Workflow C (deriving modified Humanoid AnimationClips
    /// from existing .anim assets without touching originals in assets_raw/ or source folders).
    /// Supports:
    ///   - Quantitative joint/limb/floor diagnostics on a target character rig (FootIK ON vs OFF)
    ///   - Parameterized Humanoid muscle curve clamping/remapping (e.g., ankle Foot Up-Down / Twist / Toes)
    ///   - Synchronized Foot IK goal (LeftFootQ/RightFootQ) adjustment so FootIK ON and OFF match cleanly
    /// </summary>
    public static class MotionClipDerivativeTool
    {
        private const string DefaultScenePath = "Assets/Scenes/MilltinaSoftBodyTest.unity";
        private const string DefaultSourceFolder = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1";
        private const string DefaultOutputFolder = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived";

        /// <summary>
        /// Batchmode diagnostic entry point: measures exact LowerLeg -> Foot -> Toes geometry,
        /// signed sagittal ankle bend angle, floor contact height, and tests candidate Foot Up-Down
        /// muscle targets on Milltina before baking derived clips.
        /// </summary>
        public static void InspectAnkleDiagnosticsBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string sourceFolder = GetArg(args, "-sourceFolder", DefaultSourceFolder);

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var clips = LoadClipsSorted(sourceFolder);
                if (clips.Count == 0)
                    throw new InvalidOperationException($"No AnimationClips found in '{sourceFolder}'.");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                    throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var animator = GetSceneCharacterAnimator(out GameObject charGo);
                var bodySmr = FindBodySkinnedMesh(charGo);
                var tmpBake = new Mesh();

                Transform lLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform lFoot  = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform lToes  = animator.GetBoneTransform(HumanBodyBones.LeftToes);
                Transform rLower = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                Transform rFoot  = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                Transform rToes  = animator.GetBoneTransform(HumanBodyBones.RightToes);

                // Check Milltina rest-pose foot/toe vectors and HumanTrait limits
                int mLeftFootUD = Array.IndexOf(HumanTrait.MuscleName, "Left Foot Up-Down");
                int mLeftToesUD = Array.IndexOf(HumanTrait.MuscleName, "Left Toes Up-Down");
                Debug.Log($"ANKLE_DIAG_SETUP: Character={charGo.name} LeftFootUD_Limits=[{HumanTrait.GetMuscleDefaultMin(mLeftFootUD):F1}..{HumanTrait.GetMuscleDefaultMax(mLeftFootUD):F1}]deg LeftToesUD_Limits=[{HumanTrait.GetMuscleDefaultMin(mLeftToesUD):F1}..{HumanTrait.GetMuscleDefaultMax(mLeftToesUD):F1}]deg HasToes={(lToes != null && rToes != null)}");

                MeasureFootGeometry(animator, lLower, lFoot, lToes, rLower, rFoot, rToes, bodySmr, tmpBake, "REST_POSE");

                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                // Measure all 4 clips with FootIK=false and FootIK=true
                foreach (var clip in clips)
                {
                    foreach (bool footIK in new[] { false, true })
                    {
                        var graph = PlayableGraph.Create("AnkleDiag");
                        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var output = AnimationPlayableOutput.Create(graph, "Anim", animator);
                        var playable = AnimationClipPlayable.Create(graph, clip);
                        playable.SetApplyFootIK(footIK);
                        playable.SetApplyPlayableIK(false);
                        output.SetSourcePlayable(playable);
                        graph.Play();

                        playable.SetTime(0.0);
                        graph.Evaluate(0f);
                        MeasureFootGeometry(animator, lLower, lFoot, lToes, rLower, rFoot, rToes, bodySmr, tmpBake, $"{clip.name}_t0_IK{(footIK ? "1" : "0")}");

                        playable.SetTime(clip.length * 0.5);
                        graph.Evaluate(0f);
                        MeasureFootGeometry(animator, lLower, lFoot, lToes, rLower, rFoot, rToes, bodySmr, tmpBake, $"{clip.name}_tMid_IK{(footIK ? "1" : "0")}");

                        graph.Destroy();
                    }
                }

                // Sweep candidate Foot Up-Down muscle values on PZ1_117_001 (t=0) using an in-memory clone
                var sampleClip = clips[0];
                float[] candidates = new[] { -1.80f, -1.00f, -0.60f, -0.30f, -0.15f, 0.00f, +0.30f, +0.60f, +0.85f, +1.00f };
                foreach (float targetMuscle in candidates)
                {
                    var clone = UnityEngine.Object.Instantiate(sampleClip);
                    ApplyAnkleAdjustmentInMemory(clone, animator, targetMuscle, targetMuscle, 0f, false);

                    var graph = PlayableGraph.Create("AnkleSweep");
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var output = AnimationPlayableOutput.Create(graph, "Anim", animator);
                    var playable = AnimationClipPlayable.Create(graph, clone);
                    playable.SetApplyFootIK(false);
                    playable.SetApplyPlayableIK(false);
                    output.SetSourcePlayable(playable);
                    graph.Play();

                    playable.SetTime(0.0);
                    graph.Evaluate(0f);
                    MeasureFootGeometry(animator, lLower, lFoot, lToes, rLower, rFoot, rToes, bodySmr, tmpBake, $"SWEEP_FK_muscle={targetMuscle:+0.00;-0.00;0.00}");

                    graph.Destroy();
                    UnityEngine.Object.DestroyImmediate(clone);
                }

                // Also sweep Toes Up-Down at footUD=-0.15 and measure actual toe-tip mesh vertex deformation across ALL SMRs!
                var allSmrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                foreach (var s in allSmrs) { s.forceMatrixRecalculationPerRender = true; s.updateWhenOffscreen = true; }
                float[] toeCandidates = new[] { -1.0f, -0.7f, 0.0f, +0.7f, +1.0f };
                foreach (float toeM in toeCandidates)
                {
                    var clone = UnityEngine.Object.Instantiate(sampleClip);
                    ApplyAnkleAdjustmentInMemory(clone, animator, -0.15f, -0.15f, toeM, false);

                    var graph = PlayableGraph.Create("ToesSweep");
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var output = AnimationPlayableOutput.Create(graph, "Anim", animator);
                    var playable = AnimationClipPlayable.Create(graph, clone);
                    playable.SetApplyFootIK(false);
                    playable.SetApplyPlayableIK(false);
                    output.SetSourcePlayable(playable);
                    graph.Play();

                    playable.SetTime(0.0);
                    graph.Evaluate(0f);

                    Vector3 toesFwd = lToes != null ? lToes.forward : Vector3.zero;
                    Vector3 toesUp = lToes != null ? lToes.up : Vector3.zero;
                    // Measure lowest & rearmost left-foot mesh vertices across all active SMRs (x < 0, y < 0.25, z < -0.15)
                    float minY = float.MaxValue, minZ = float.MaxValue;
                    Vector3 lowestPt = Vector3.zero, rearPt = Vector3.zero;
                    string hitSmr = "none";
                    foreach (var s in allSmrs)
                    {
                        if (s == null || s.sharedMesh == null) continue;
                        s.BakeMesh(tmpBake);
                        var l2w = s.transform.localToWorldMatrix;
                        foreach (var v in tmpBake.vertices)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(v);
                            if (wp.x < 0f && wp.y < 0.25f && wp.z < -0.15f)
                            {
                                if (wp.y < minY) { minY = wp.y; lowestPt = wp; hitSmr = s.name; }
                                if (wp.z < minZ) { minZ = wp.z; rearPt = wp; }
                            }
                        }
                    }
                    Debug.Log($"TOES_DIAG[toesUD={toeM:+0.00;-0.00;0.00}]: SMR={hitSmr} ToesLocalRot={lToes.localEulerAngles} LowestFoot=({lowestPt.y:F4},{lowestPt.z:F4}) RearFoot=({rearPt.y:F4},{rearPt.z:F4}) ToesUpYZ=({toesUp.y:+0.00;-0.00},{toesUp.z:+0.00;-0.00})");

                    graph.Destroy();
                    UnityEngine.Object.DestroyImmediate(clone);
                }

                UnityEngine.Object.DestroyImmediate(tmpBake);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("ANKLE_DIAG_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Batchmode derivation entry point: duplicates all .anim clips from -sourceFolder into -outputFolder
        /// with suffix -suffix, applies natural ankle angle adjustment (preserving dynamic relative motion
        /// within [minFootUD, maxFootUD] and optional toes angle), synchronizes Foot IK goal curves (LeftFootQ/RightFootQ)
        /// so both FootIK=true and FootIK=false produce identical natural foot angles, and verifies geometry.
        /// CLI args:
        ///   -previewScene, -sourceFolder, -outputFolder, -suffix
        ///   -footUDTarget (e.g. -0.75) -footUDScale (e.g. 0.5, preserves subtle motion around target)
        ///   -footUDMin (e.g. -0.95) -footUDMax (e.g. 0.40)
        ///   -toesUD (e.g. 0.0)
        ///   -syncFootIK (true/false, default true)
        /// </summary>
        public static void DeriveAnkleAdjustedClipsBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string sourceFolder = GetArg(args, "-sourceFolder", DefaultSourceFolder);
                string outputFolder = GetArg(args, "-outputFolder", DefaultOutputFolder);
                string suffix = GetArg(args, "-suffix", "_ankleFix_v01");

                float footUDTarget = float.Parse(GetArg(args, "-footUDTarget", "-0.75"), CultureInfo.InvariantCulture);
                float footUDMotionScale = float.Parse(GetArg(args, "-footUDScale", "0.60"), CultureInfo.InvariantCulture);
                float footUDMin = float.Parse(GetArg(args, "-footUDMin", "-0.95"), CultureInfo.InvariantCulture);
                float footUDMax = float.Parse(GetArg(args, "-footUDMax", "0.35"), CultureInfo.InvariantCulture);
                float toesUD = float.Parse(GetArg(args, "-toesUD", "0.0"), CultureInfo.InvariantCulture);
                bool syncFootIK = !string.Equals(GetArg(args, "-syncFootIK", "true"), "false", StringComparison.OrdinalIgnoreCase);

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var clips = LoadClipsSorted(sourceFolder);
                if (clips.Count == 0)
                    throw new InvalidOperationException($"No AnimationClips found in '{sourceFolder}'.");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                    throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var animator = GetSceneCharacterAnimator(out GameObject charGo);
                var bodySmr = FindBodySkinnedMesh(charGo);
                var tmpBake = new Mesh();

                Transform lLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform lFoot  = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform lToes  = animator.GetBoneTransform(HumanBodyBones.LeftToes);
                Transform rLower = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                Transform rFoot  = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                Transform rToes  = animator.GetBoneTransform(HumanBodyBones.RightToes);

                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                EnsureAssetFolder(outputFolder);
                var derivedPaths = new List<string>();

                foreach (var srcClip in clips)
                {
                    string outName = srcClip.name + suffix;
                    string outPath = $"{outputFolder}/{outName}.anim";

                    // Duplicate cleanly from source .anim asset
                    var derived = UnityEngine.Object.Instantiate(srcClip);
                    derived.name = outName;

                    ApplyRemappedAnkleAdjustment(
                        derived,
                        animator,
                        footUDTarget,
                        footUDMotionScale,
                        footUDMin,
                        footUDMax,
                        toesUD,
                        syncFootIK);

                    if (AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath) != null)
                    {
                        AssetDatabase.DeleteAsset(outPath);
                    }
                    AssetDatabase.CreateAsset(derived, outPath);
                    derivedPaths.Add(outPath);

                    // Verify derived clip with BOTH FootIK=false and FootIK=true
                    var savedClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);
                    foreach (bool footIK in new[] { false, true })
                    {
                        var graph = PlayableGraph.Create("VerifyDerived");
                        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var output = AnimationPlayableOutput.Create(graph, "Anim", animator);
                        var playable = AnimationClipPlayable.Create(graph, savedClip);
                        playable.SetApplyFootIK(footIK);
                        playable.SetApplyPlayableIK(false);
                        output.SetSourcePlayable(playable);
                        graph.Play();

                        playable.SetTime(0.0);
                        graph.Evaluate(0f);
                        MeasureFootGeometry(animator, lLower, lFoot, lToes, rLower, rFoot, rToes, bodySmr, tmpBake, $"DERIVED_{outName}_t0_IK{(footIK ? "1" : "0")}");

                        playable.SetTime(savedClip.length * 0.5);
                        graph.Evaluate(0f);
                        MeasureFootGeometry(animator, lLower, lFoot, lToes, rLower, rFoot, rToes, bodySmr, tmpBake, $"DERIVED_{outName}_tMid_IK{(footIK ? "1" : "0")}");

                        graph.Destroy();
                    }
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                UnityEngine.Object.DestroyImmediate(tmpBake);

                string json = "{"
                    + $"\"source_folder\":\"{sourceFolder}\","
                    + $"\"output_folder\":\"{outputFolder}\","
                    + $"\"suffix\":\"{suffix}\","
                    + $"\"foot_ud_target\":{footUDTarget.ToString("F3", CultureInfo.InvariantCulture)},"
                    + $"\"foot_ud_scale\":{footUDMotionScale.ToString("F3", CultureInfo.InvariantCulture)},"
                    + $"\"toes_ud\":{toesUD.ToString("F3", CultureInfo.InvariantCulture)},"
                    + $"\"sync_foot_ik\":{(syncFootIK ? "true" : "false")},"
                    + $"\"derived_count\":{derivedPaths.Count},"
                    + $"\"derived_paths\":[{string.Join(",", derivedPaths.Select(p => $"\"{p}\""))}]"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("DERIVE_CLIP_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Measures palm-center drift between v02 (before wrist fix) and v03 (after wrist fix),
        /// plus finite-difference sensitivities of PalmCenter and Elbow w.r.t. Arm Down-Up, Arm Front-Back,
        /// Arm Twist In-Out, and Forearm Stretch, so we can bring the dorsiflexed palm right back to v02's
        /// exact distance from the body/breasts!
        /// </summary>
        public static void InspectPalmMatchBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string refFolder = GetArg(args, "-sourceFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived_v02");
                string curFolder = GetArg(args, "-compareFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived_v03");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var refClips = LoadClipsSorted(refFolder);
                var curClips = LoadClipsSorted(curFolder);
                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var animator = GetSceneCharacterAnimator(out _);
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
                Transform lUpper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                Transform lLow   = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform lHand  = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform lMid   = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                Transform lMidI  = animator.GetBoneTransform(HumanBodyBones.LeftMiddleIntermediate);
                Transform rLow   = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                Transform rHand  = animator.GetBoneTransform(HumanBodyBones.RightHand);
                Transform rMid   = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                Transform rMidI  = animator.GetBoneTransform(HumanBodyBones.RightMiddleIntermediate);

                Vector3 PalmOf(Transform h, Transform m, Transform mi)
                {
                    Vector3 p = (h.position + m.position) * 0.5f;
                    if (mi != null) p = (h.position * 0.35f + m.position * 0.45f + mi.position * 0.20f);
                    return p;
                }

                void SampleClip(AnimationClip clip, float t, out Vector3 pL, out Vector3 pR, out Vector3 hL, out Vector3 eL, out Vector3 mL)
                {
                    var g = PlayableGraph.Create("PalmSample");
                    g.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var o = AnimationPlayableOutput.Create(g, "Anim", animator);
                    var pl = AnimationClipPlayable.Create(g, clip);
                    pl.SetApplyFootIK(true); pl.SetApplyPlayableIK(false);
                    o.SetSourcePlayable(pl); g.Play();
                    pl.SetTime(t); g.Evaluate(0f);
                    pL = PalmOf(lHand, lMid, lMidI);
                    pR = PalmOf(rHand, rMid, rMidI);
                    hL = lHand.position;
                    eL = lLow.position;
                    mL = lMid.position;
                    g.Destroy();
                }

                for (int i = 0; i < Mathf.Min(refClips.Count, curClips.Count); i++)
                {
                    SampleClip(refClips[i], 0f, out var rpL, out var rpR, out var rhL, out var reL, out var rmL);
                    SampleClip(curClips[i], 0f, out var cpL, out var cpR, out var chL, out var ceL, out var cmL);
                    Vector3 dL = (cpL - rpL) * 100f;
                    Vector3 dR = (cpR - rpR) * 100f;
                    Vector3 dmL = (cmL - rmL) * 100f;
                    Debug.Log($"PALM_DIFF[{i+1} {refClips[i].name}]: L_Palm(v02={rpL:F3} -> v03={cpL:F3}, dCm=({dL.x:+0.0;-0.0},{dL.y:+0.0;-0.0},{dL.z:+0.0;-0.0})) | L_MidProx dCm=({dmL.x:+0.0;-0.0},{dmL.y:+0.0;-0.0},{dmL.z:+0.0;-0.0}) | R_Palm dCm=({dR.x:+0.0;-0.0},{dR.y:+0.0;-0.0},{dR.z:+0.0;-0.0})");
                }

                // Check finite-difference sensitivity of Left PalmCenter and Left Elbow to +0.10 muscle offset on clip 0
                string[] muscles = new[] { "Left Arm Down-Up", "Left Arm Front-Back", "Left Arm Twist In-Out", "Left Forearm Stretch", "Left Shoulder Front-Back" };
                SampleClip(curClips[0], 0f, out var basePL, out _, out _, out var baseEL, out _);
                foreach (string mName in muscles)
                {
                    var clone = UnityEngine.Object.Instantiate(curClips[0]);
                    OffsetSingleMuscle(clone, mName, +0.10f);
                    SampleClip(clone, 0f, out var pL, out _, out _, out var eL, out _);
                    Vector3 dp = (pL - basePL) * 100f;
                    Vector3 de = (eL - baseEL) * 100f;
                    Debug.Log($"PALM_SENS[{mName} +0.10]: dPalmCm=({dp.x:+0.00;-0.00},{dp.y:+0.00;-0.00},{dp.z:+0.00;-0.00}) dElbowCm=({de.x:+0.00;-0.00},{de.y:+0.00;-0.00},{de.z:+0.00;-0.00})");
                    UnityEngine.Object.DestroyImmediate(clone);
                }

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("PALM_MATCH_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Measures exact Milltina leg muscle signs and 3D bone/mesh geometry (Hips, Knee, Foot, Toes,
        /// shin-to-floor angle, foot-to-floor angle, thigh-to-shin fold angle, min lower-body mesh Y)
        /// across candidate Seiza (正座) poses so we hit an anatomically natural, floor-grounded Seiza
        /// on the first shot while keeping v05's exact upper body, arms, wrists, and hands!
        /// </summary>
        public static void InspectSeizaGeometryBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string sourceFolder = GetArg(args, "-sourceFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived_v05");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var clips = LoadClipsSorted(sourceFolder);
                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var animator = GetSceneCharacterAnimator(out GameObject charGo);
                var bodySmr = FindBodySkinnedMesh(charGo);
                bodySmr.forceMatrixRecalculationPerRender = true;
                bodySmr.updateWhenOffscreen = true;

                int mUL = Array.IndexOf(HumanTrait.MuscleName, "Left Upper Leg Front-Back");
                int mLL = Array.IndexOf(HumanTrait.MuscleName, "Left Lower Leg Stretch");
                int mFU = Array.IndexOf(HumanTrait.MuscleName, "Left Foot Up-Down");
                Debug.Log($"SEIZA_LIMITS: UpperLegFB=[{HumanTrait.GetMuscleDefaultMin(mUL):F1}..{HumanTrait.GetMuscleDefaultMax(mUL):F1}] LowerLegStretch=[{HumanTrait.GetMuscleDefaultMin(mLL):F1}..{HumanTrait.GetMuscleDefaultMax(mLL):F1}] FootUD=[{HumanTrait.GetMuscleDefaultMin(mFU):F1}..{HumanTrait.GetMuscleDefaultMax(mFU):F1}] HumanScale={animator.humanScale:F4}");

                Transform hips   = animator.GetBoneTransform(HumanBodyBones.Hips);
                Transform lUpper = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                Transform lLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform lFoot  = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform lToes  = animator.GetBoneTransform(HumanBodyBones.LeftToes);
                Transform rFoot  = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                Transform rToes  = animator.GetBoneTransform(HumanBodyBones.RightToes);
                Transform chest  = animator.GetBoneTransform(HumanBodyBones.Chest);

                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                var tmpBake = new Mesh();
                var sampleClip = clips[0];

                void EvalAndLog(AnimationClip clip, string tag)
                {
                    var g = PlayableGraph.Create("SeizaEval");
                    g.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var o = AnimationPlayableOutput.Create(g, "Anim", animator);
                    var pl = AnimationClipPlayable.Create(g, clip);
                    pl.SetApplyFootIK(false); pl.SetApplyPlayableIK(false);
                    o.SetSourcePlayable(pl); g.Play();
                    pl.SetTime(0.0); g.Evaluate(0f);

                    Vector3 shinDir = (lFoot.position - lLower.position).normalized; // Knee -> Foot
                    Vector3 thighDir = (lLower.position - lUpper.position).normalized; // Hip -> Knee
                    Vector3 footDir = (lToes.position - lFoot.position).normalized; // Foot -> Toes
                    float shinElDeg = Mathf.Asin(Mathf.Clamp(shinDir.y, -1f, 1f)) * Mathf.Rad2Deg;
                    float footElDeg = Mathf.Asin(Mathf.Clamp(footDir.y, -1f, 1f)) * Mathf.Rad2Deg;
                    float kneeFoldDeg = Vector3.Angle(-thighDir, shinDir); // 180=straight, ~30=deep seiza fold
                    float shinFootDeg = Vector3.Angle(-shinDir, footDir); // ~165-175 = instep straight along floor

                    float minY = float.MaxValue;
                    bodySmr.BakeMesh(tmpBake);
                    var l2w = bodySmr.transform.localToWorldMatrix;
                    foreach (var v in tmpBake.vertices)
                    {
                        float wy = l2w.MultiplyPoint3x4(v).y;
                        if (wy < minY) minY = wy;
                    }

                    Debug.Log(
                        $"SEIZA_DIAG[{tag}]: HipsY={hips.position.y:F3} ChestFwd=({chest.forward.y:+0.00;-0.00},{chest.forward.z:+0.00;-0.00}) " +
                        $"Knee=({lLower.position.y:F3},{lLower.position.z:F3}) Foot=({lFoot.position.x:F3},{lFoot.position.y:F3},{lFoot.position.z:F3}) Toes=({lToes.position.x:F3},{lToes.position.y:F3},{lToes.position.z:F3}) | " +
                        $"ShinEl={shinElDeg:+0.0;-0.0}deg FootEl={footElDeg:+0.0;-0.0}deg KneeFold={kneeFoldDeg:F1}deg ShinFoot={shinFootDeg:F1}deg | MinBodyY={minY:F4}m");

                    g.Destroy();
                }

                EvalAndLog(sampleClip, "V05_KNEEL");

                // Test Seiza candidates (NEGATIVE UpperLegFB flexes thigh forward so knees stay in front & shins lie flat!)
                (float ulFB, float llStr, float footUD, float toesUD, float ulIO, string lbl)[] cands = new[]
                {
                    (-0.62f, -0.76f, +0.70f, +0.10f, -0.04f, "UL=-0.62,LL=-0.76,FU=+0.70"),
                    (-0.68f, -0.82f, +0.70f, +0.10f, -0.04f, "UL=-0.68,LL=-0.82,FU=+0.70"),
                    (-0.72f, -0.85f, +0.75f, +0.10f, -0.04f, "UL=-0.72,LL=-0.85,FU=+0.75"),
                    (-0.76f, -0.88f, +0.75f, +0.15f, -0.04f, "UL=-0.76,LL=-0.88,FU=+0.75"),
                    (-0.80f, -0.90f, +0.80f, +0.15f, -0.04f, "UL=-0.80,LL=-0.90,FU=+0.80"),
                    (-0.74f, -0.85f, +0.60f, +0.05f, -0.05f, "UL=-0.74,LL=-0.85,FU=+0.60"),
                    (-0.74f, -0.85f, +0.85f, +0.20f, -0.05f, "UL=-0.74,LL=-0.85,FU=+0.85"),
                };
                foreach (var c in cands)
                {
                    var clone = UnityEngine.Object.Instantiate(sampleClip);
                    ApplySeizaLowerBodyInMemory(clone, animator, bodySmr, tmpBake, c.ulFB, c.llStr, c.footUD, c.toesUD, c.ulIO, 0.35f, false);
                    EvalAndLog(clone, c.lbl);
                    UnityEngine.Object.DestroyImmediate(clone);
                }

                UnityEngine.Object.DestroyImmediate(tmpBake);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("SEIZA_DIAG_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Batchmode derivation entry point: converts kneeling clips (e.g., Paizuri_Vol1_Derived_v05) into
        /// natural Seiza (正座) clips while keeping 100% of v05's approved upper body, chest, arms, wrists, and hands!
        /// Automatically grounds RootT.y so lowest knee/shin/foot mesh sits cleanly at y=0, and synchronizes
        /// LeftFootT/Q and RightFootT/Q via closed-loop FootIK matching so IK=ON and IK=OFF match cleanly.
        /// </summary>
        public static void DeriveSeizaClipsBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string sourceFolder = GetArg(args, "-sourceFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived_v05");
                string outputFolder = GetArg(args, "-outputFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Seiza_v01");
                string stripSuffix = GetArg(args, "-stripSuffix", "_v05");
                string suffix = GetArg(args, "-suffix", "_seiza_v01");

                float ulFB = float.Parse(GetArg(args, "-ulFB", "-0.64"), CultureInfo.InvariantCulture);
                float llStretch = float.Parse(GetArg(args, "-llStretch", "-0.85"), CultureInfo.InvariantCulture);
                float footUD = float.Parse(GetArg(args, "-footUD", "0.94"), CultureInfo.InvariantCulture);
                float toesUD = float.Parse(GetArg(args, "-toesUD", "0.15"), CultureInfo.InvariantCulture);
                float ulIO = float.Parse(GetArg(args, "-ulIO", "-0.04"), CultureInfo.InvariantCulture);
                float motionScale = float.Parse(GetArg(args, "-legMotionScale", "0.0"), CultureInfo.InvariantCulture);
                float rootPitchDeg = float.Parse(GetArg(args, "-rootPitchDeg", "5.0"), CultureInfo.InvariantCulture);
                float torsoLeanTransfer = float.Parse(GetArg(args, "-torsoLeanTransfer", "0.45"), CultureInfo.InvariantCulture);
                bool lockPelvis = !string.Equals(GetArg(args, "-lockPelvis", "true"), "false", StringComparison.OrdinalIgnoreCase);
                bool syncFootIK = !string.Equals(GetArg(args, "-syncFootIK", "true"), "false", StringComparison.OrdinalIgnoreCase);

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var clips = LoadClipsSorted(sourceFolder);
                if (clips.Count == 0) throw new InvalidOperationException($"No AnimationClips found in '{sourceFolder}'.");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var animator = GetSceneCharacterAnimator(out GameObject charGo);
                var bodySmr = FindBodySkinnedMesh(charGo);
                bodySmr.forceMatrixRecalculationPerRender = true;
                bodySmr.updateWhenOffscreen = true;

                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                var tmpBake = new Mesh();
                Transform hips   = animator.GetBoneTransform(HumanBodyBones.Hips);
                Transform lUpper = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                Transform lLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform lFoot  = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform lToes  = animator.GetBoneTransform(HumanBodyBones.LeftToes);

                EnsureAssetFolder(outputFolder);
                var derivedPaths = new List<string>();

                foreach (var srcClip in clips)
                {
                    string baseName = (!string.IsNullOrEmpty(stripSuffix) && srcClip.name.EndsWith(stripSuffix, StringComparison.OrdinalIgnoreCase))
                        ? srcClip.name.Substring(0, srcClip.name.Length - stripSuffix.Length)
                        : srcClip.name;
                    string outName = baseName + suffix;
                    string outPath = $"{outputFolder}/{outName}.anim";

                    var derived = UnityEngine.Object.Instantiate(srcClip);
                    derived.name = outName;

                    ApplySeizaLowerBodyInMemory(derived, animator, bodySmr, tmpBake, ulFB, llStretch, footUD, toesUD, ulIO, motionScale, syncFootIK, lockPelvis, rootPitchDeg, torsoLeanTransfer);

                    if (AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath) != null)
                        AssetDatabase.DeleteAsset(outPath);
                    AssetDatabase.CreateAsset(derived, outPath);
                    derivedPaths.Add(outPath);

                    // Verify both FootIK=false and FootIK=true across full clip (min/max knee/foot disp + torso lean!)
                    var saved = AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);
                    Transform chestTr = animator.GetBoneTransform(HumanBodyBones.Chest);
                    foreach (bool ik in new[] { false, true })
                    {
                        var g = PlayableGraph.Create("VerifySeiza"); g.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var o = AnimationPlayableOutput.Create(g, "Anim", animator);
                        var pl = AnimationClipPlayable.Create(g, saved);
                        pl.SetApplyFootIK(ik); pl.SetApplyPlayableIK(false);
                        o.SetSourcePlayable(pl); g.Play();

                        Vector3 k0 = Vector3.zero, f0 = Vector3.zero;
                        float maxKneeDispMm = 0f, maxFootDispMm = 0f;
                        float minTorsoLean = 999f, maxTorsoLean = -999f;
                        float shinEl = 0f, footEl = 0f, kneeFold = 0f, minY = float.MaxValue;
                        for (int s = 0; s < 12; s++)
                        {
                            pl.SetTime((double)s / 12 * Mathf.Max(0.05f, saved.length));
                            g.Evaluate(0f);
                            if (s == 0)
                            {
                                k0 = lLower.position; f0 = lFoot.position;
                                Vector3 shinDir = (lFoot.position - lLower.position).normalized;
                                Vector3 thighDir = (lLower.position - lUpper.position).normalized;
                                Vector3 footDir = (lToes.position - lFoot.position).normalized;
                                shinEl = Mathf.Asin(Mathf.Clamp(shinDir.y, -1f, 1f)) * Mathf.Rad2Deg;
                                footEl = Mathf.Asin(Mathf.Clamp(footDir.y, -1f, 1f)) * Mathf.Rad2Deg;
                                kneeFold = Vector3.Angle(-thighDir, shinDir);
                            }
                            else
                            {
                                maxKneeDispMm = Mathf.Max(maxKneeDispMm, Vector3.Distance(lLower.position, k0) * 1000f);
                                maxFootDispMm = Mathf.Max(maxFootDispMm, Vector3.Distance(lFoot.position, f0) * 1000f);
                            }
                            if (chestTr != null)
                            {
                                // Forward lean angle of torso axis (Hips -> Chest) relative to vertical +Y
                                Vector3 torsoUp = (chestTr.position - hips.position).normalized;
                                float leanDeg = Mathf.Atan2(torsoUp.z, torsoUp.y) * Mathf.Rad2Deg;
                                if (leanDeg < minTorsoLean) minTorsoLean = leanDeg;
                                if (leanDeg > maxTorsoLean) maxTorsoLean = leanDeg;
                            }
                            if (s % 4 == 0)
                            {
                                bodySmr.BakeMesh(tmpBake);
                                var l2w = bodySmr.transform.localToWorldMatrix;
                                foreach (var v in tmpBake.vertices) { float wy = l2w.MultiplyPoint3x4(v).y; if (wy < minY) minY = wy; }
                            }
                        }

                        Debug.Log($"SEIZA_VERIFY[{outName} IK{(ik ? "1" : "0")}]: HipsY={hips.position.y:F3} KneeDisp={maxKneeDispMm:F1}mm FootDisp={maxFootDispMm:F1}mm | TorsoLean=[{minTorsoLean:F1}..{maxTorsoLean:F1}]deg | ShinEl={shinEl:+0.0;-0.0}deg FootEl={footEl:+0.0;-0.0}deg KneeFold={kneeFold:F1}deg | MinBodyY={minY:F4}m");
                        g.Destroy();
                    }
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                UnityEngine.Object.DestroyImmediate(tmpBake);

                string json = "{"
                    + $"\"source_folder\":\"{sourceFolder}\","
                    + $"\"output_folder\":\"{outputFolder}\","
                    + $"\"ul_fb\":{ulFB.ToString("F3", CultureInfo.InvariantCulture)},"
                    + $"\"ll_stretch\":{llStretch.ToString("F3", CultureInfo.InvariantCulture)},"
                    + $"\"foot_ud\":{footUD.ToString("F3", CultureInfo.InvariantCulture)},"
                    + $"\"toes_ud\":{toesUD.ToString("F3", CultureInfo.InvariantCulture)},"
                    + $"\"derived_count\":{derivedPaths.Count},"
                    + $"\"derived_paths\":[{string.Join(",", derivedPaths.Select(p => $"\"{p}\""))}]"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("SEIZA_DERIVE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private static void ApplySeizaLowerBodyInMemory(
            AnimationClip clip,
            Animator animator,
            SkinnedMeshRenderer bodySmr,
            Mesh tmpBake,
            float targetUpperLegFB,
            float targetLowerLegStretch,
            float targetFootUD,
            float targetToesUD,
            float targetUpperLegIO,
            float legMotionScale,
            bool syncFootIK,
            bool lockPelvis = false,
            float fixedRootPitchDeg = 5.0f,
            float torsoLeanTransfer = 0.45f)
        {
            var bindings = AnimationUtility.GetCurveBindings(clip);
            EditorCurveBinding? bLUL_FB = null, bRUL_FB = null;
            EditorCurveBinding? bLUL_IO = null, bRUL_IO = null;
            EditorCurveBinding? bLUL_Tw = null, bRUL_Tw = null;
            EditorCurveBinding? bLLL_Str = null, bRLL_Str = null;
            EditorCurveBinding? bLLL_Tw = null, bRLL_Tw = null;
            EditorCurveBinding? bLF_UD = null, bRF_UD = null;
            EditorCurveBinding? bLF_Tw = null, bRF_Tw = null;
            EditorCurveBinding? bLT_UD = null, bRT_UD = null;
            EditorCurveBinding? bSpineFB = null, bSpineLR = null, bSpineTw = null;
            EditorCurveBinding? bChestFB = null;
            EditorCurveBinding? bRootTx = null, bRootTy = null, bRootTz = null;
            var lFootQ = new Dictionary<string, EditorCurveBinding>();
            var rFootQ = new Dictionary<string, EditorCurveBinding>();
            var lFootT = new Dictionary<string, EditorCurveBinding>();
            var rFootT = new Dictionary<string, EditorCurveBinding>();
            var rootQ = new Dictionary<string, EditorCurveBinding>();

            foreach (var b in bindings)
            {
                switch (b.propertyName)
                {
                    case "Left Upper Leg Front-Back": bLUL_FB = b; break;
                    case "Right Upper Leg Front-Back": bRUL_FB = b; break;
                    case "Left Upper Leg In-Out": bLUL_IO = b; break;
                    case "Right Upper Leg In-Out": bRUL_IO = b; break;
                    case "Left Upper Leg Twist In-Out": bLUL_Tw = b; break;
                    case "Right Upper Leg Twist In-Out": bRUL_Tw = b; break;
                    case "Left Lower Leg Stretch": bLLL_Str = b; break;
                    case "Right Lower Leg Stretch": bRLL_Str = b; break;
                    case "Left Lower Leg Twist In-Out": bLLL_Tw = b; break;
                    case "Right Lower Leg Twist In-Out": bRLL_Tw = b; break;
                    case "Left Foot Up-Down": bLF_UD = b; break;
                    case "Right Foot Up-Down": bRF_UD = b; break;
                    case "Left Foot Twist In-Out": bLF_Tw = b; break;
                    case "Right Foot Twist In-Out": bRF_Tw = b; break;
                    case "Left Toes Up-Down": bLT_UD = b; break;
                    case "Right Toes Up-Down": bRT_UD = b; break;
                    case "Spine Front-Back": bSpineFB = b; break;
                    case "Spine Left-Right": bSpineLR = b; break;
                    case "Spine Twist Left-Right": bSpineTw = b; break;
                    case "Chest Front-Back": bChestFB = b; break;
                    case "RootT.x": bRootTx = b; break;
                    case "RootT.y": bRootTy = b; break;
                    case "RootT.z": bRootTz = b; break;
                    default:
                        if (b.propertyName.StartsWith("LeftFootQ.", StringComparison.Ordinal)) lFootQ[b.propertyName] = b;
                        else if (b.propertyName.StartsWith("RightFootQ.", StringComparison.Ordinal)) rFootQ[b.propertyName] = b;
                        else if (b.propertyName.StartsWith("LeftFootT.", StringComparison.Ordinal)) lFootT[b.propertyName] = b;
                        else if (b.propertyName.StartsWith("RightFootT.", StringComparison.Ordinal)) rFootT[b.propertyName] = b;
                        else if (b.propertyName.StartsWith("RootQ.", StringComparison.Ordinal)) rootQ[b.propertyName] = b;
                        break;
                }
            }

            // Capture original FK foot rotations & sample times BEFORE editing (for exact FootIK Q/T sync)
            float[] sampleTimes = null;
            if (bLF_UD.HasValue)
            {
                var c = AnimationUtility.GetEditorCurve(clip, bLF_UD.Value);
                if (c != null && c.keys.Length > 0) sampleTimes = c.keys.Select(k => k.time).ToArray();
            }
            if (sampleTimes == null || sampleTimes.Length == 0)
            {
                int n = Mathf.Max(2, Mathf.RoundToInt(clip.length * clip.frameRate) + 1);
                sampleTimes = Enumerable.Range(0, n).Select(i => Mathf.Min(clip.length, i / clip.frameRate)).ToArray();
            }

            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform lLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform rLower = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            Transform lFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            Quaternion[] origLFootWorld = null, origRFootWorld = null, origLGoalQ = null, origRGoalQ = null, origBodyRotAtTime = null, newBodyRotAtTime = null;
            Quaternion[] origHipsWorld = null;

            if (lFoot != null && rFoot != null && hips != null)
            {
                origLFootWorld = new Quaternion[sampleTimes.Length];
                origRFootWorld = new Quaternion[sampleTimes.Length];
                origHipsWorld = new Quaternion[sampleTimes.Length];
                origLGoalQ = new Quaternion[sampleTimes.Length];
                origRGoalQ = new Quaternion[sampleTimes.Length];
                origBodyRotAtTime = new Quaternion[sampleTimes.Length];
                newBodyRotAtTime = new Quaternion[sampleTimes.Length];

                AnimationCurve cLQx = lFootQ.ContainsKey("LeftFootQ.x") ? AnimationUtility.GetEditorCurve(clip, lFootQ["LeftFootQ.x"]) : null;
                AnimationCurve cLQy = lFootQ.ContainsKey("LeftFootQ.y") ? AnimationUtility.GetEditorCurve(clip, lFootQ["LeftFootQ.y"]) : null;
                AnimationCurve cLQz = lFootQ.ContainsKey("LeftFootQ.z") ? AnimationUtility.GetEditorCurve(clip, lFootQ["LeftFootQ.z"]) : null;
                AnimationCurve cLQw = lFootQ.ContainsKey("LeftFootQ.w") ? AnimationUtility.GetEditorCurve(clip, lFootQ["LeftFootQ.w"]) : null;
                AnimationCurve cRQx = rFootQ.ContainsKey("RightFootQ.x") ? AnimationUtility.GetEditorCurve(clip, rFootQ["RightFootQ.x"]) : null;
                AnimationCurve cRQy = rFootQ.ContainsKey("RightFootQ.y") ? AnimationUtility.GetEditorCurve(clip, rFootQ["RightFootQ.y"]) : null;
                AnimationCurve cRQz = rFootQ.ContainsKey("RightFootQ.z") ? AnimationUtility.GetEditorCurve(clip, rFootQ["RightFootQ.z"]) : null;
                AnimationCurve cRQw = rFootQ.ContainsKey("RightFootQ.w") ? AnimationUtility.GetEditorCurve(clip, rFootQ["RightFootQ.w"]) : null;
                AnimationCurve cRootQx = rootQ.ContainsKey("RootQ.x") ? AnimationUtility.GetEditorCurve(clip, rootQ["RootQ.x"]) : null;
                AnimationCurve cRootQy = rootQ.ContainsKey("RootQ.y") ? AnimationUtility.GetEditorCurve(clip, rootQ["RootQ.y"]) : null;
                AnimationCurve cRootQz = rootQ.ContainsKey("RootQ.z") ? AnimationUtility.GetEditorCurve(clip, rootQ["RootQ.z"]) : null;
                AnimationCurve cRootQw = rootQ.ContainsKey("RootQ.w") ? AnimationUtility.GetEditorCurve(clip, rootQ["RootQ.w"]) : null;

                var g0 = PlayableGraph.Create("SeizaOrigFK"); g0.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var o0 = AnimationPlayableOutput.Create(g0, "Anim", animator);
                var p0 = AnimationClipPlayable.Create(g0, clip); p0.SetApplyFootIK(false); p0.SetApplyPlayableIK(false);
                o0.SetSourcePlayable(p0); g0.Play();
                for (int i = 0; i < sampleTimes.Length; i++)
                {
                    float t = sampleTimes[i]; p0.SetTime(t); g0.Evaluate(0f);
                    origLFootWorld[i] = lFoot.rotation; origRFootWorld[i] = rFoot.rotation;
                    origHipsWorld[i] = hips.rotation;
                    origLGoalQ[i] = (cLQx != null) ? new Quaternion(cLQx.Evaluate(t), cLQy.Evaluate(t), cLQz.Evaluate(t), cLQw.Evaluate(t)).normalized : Quaternion.identity;
                    origRGoalQ[i] = (cRQx != null) ? new Quaternion(cRQx.Evaluate(t), cRQy.Evaluate(t), cRQz.Evaluate(t), cRQw.Evaluate(t)).normalized : Quaternion.identity;
                    origBodyRotAtTime[i] = (cRootQx != null && cRootQy != null && cRootQz != null && cRootQw != null)
                        ? new Quaternion(cRootQx.Evaluate(t), cRootQy.Evaluate(t), cRootQz.Evaluate(t), cRootQw.Evaluate(t)).normalized
                        : Quaternion.identity;
                    newBodyRotAtTime[i] = origBodyRotAtTime[i];
                }
                g0.Destroy();
            }

            // 1a. If lockPelvis: transfer original Hips pitch/yaw/roll cleanly into Spine (65%) + Chest (35%)
            //     so even torsoLeanTransfer=1.0 reproduces the exact original forward lean without hitting muscle clamps!
            if (lockPelvis && origHipsWorld != null)
            {
                AnimationCurve cSpFB = bSpineFB.HasValue ? AnimationUtility.GetEditorCurve(clip, bSpineFB.Value) : null;
                AnimationCurve cChFB = bChestFB.HasValue ? AnimationUtility.GetEditorCurve(clip, bChestFB.Value) : null;
                AnimationCurve cSpLR = bSpineLR.HasValue ? AnimationUtility.GetEditorCurve(clip, bSpineLR.Value) : null;
                AnimationCurve cSpTw = bSpineTw.HasValue ? AnimationUtility.GetEditorCurve(clip, bSpineTw.Value) : null;
                var kSpFB = cSpFB != null ? new Keyframe[sampleTimes.Length] : null;
                var kChFB = cChFB != null ? new Keyframe[sampleTimes.Length] : null;
                var kSpLR = cSpLR != null ? new Keyframe[sampleTimes.Length] : null;
                var kSpTw = cSpTw != null ? new Keyframe[sampleTimes.Length] : null;

                float spineShare = (kChFB != null) ? 0.65f : 1.00f;
                float chestShare = (kChFB != null) ? 0.35f : 0.00f;

                for (int i = 0; i < sampleTimes.Length; i++)
                {
                    float t = sampleTimes[i];
                    Vector3 eul = origHipsWorld[i].eulerAngles;
                    float pitchDeg = eul.x > 180f ? eul.x - 360f : eul.x;
                    float yawDeg   = eul.y > 180f ? eul.y - 360f : eul.y;
                    float rollDeg  = eul.z > 180f ? eul.z - 360f : eul.z;

                    float excessPitch = (pitchDeg - fixedRootPitchDeg) * torsoLeanTransfer;
                    // Unity Spine/Chest Front-Back: negative = forward bend (-40 deg per -1.0)
                    if (kSpFB != null)
                    {
                        float newSp = Mathf.Clamp(cSpFB.Evaluate(t) - (excessPitch * spineShare) / 40f, -0.95f, 0.95f);
                        kSpFB[i] = new Keyframe(t, newSp);
                    }
                    if (kChFB != null)
                    {
                        float newCh = Mathf.Clamp(cChFB.Evaluate(t) - (excessPitch * chestShare) / 40f, -0.95f, 0.95f);
                        kChFB[i] = new Keyframe(t, newCh);
                    }
                    if (kSpLR != null)
                    {
                        float newLR = Mathf.Clamp(cSpLR.Evaluate(t) - (rollDeg * 0.55f) / 40f, -0.70f, 0.70f);
                        kSpLR[i] = new Keyframe(t, newLR);
                    }
                    if (kSpTw != null)
                    {
                        float newTw = Mathf.Clamp(cSpTw.Evaluate(t) + (yawDeg * 0.55f) / 40f, -0.70f, 0.70f);
                        kSpTw[i] = new Keyframe(t, newTw);
                    }
                }
                if (kSpFB != null) SetSmoothCurve(clip, bSpineFB.Value, kSpFB);
                if (kChFB != null) SetSmoothCurve(clip, bChestFB.Value, kChFB);
                if (kSpLR != null) SetSmoothCurve(clip, bSpineLR.Value, kSpLR);
                if (kSpTw != null) SetSmoothCurve(clip, bSpineTw.Value, kSpTw);
            }

            // 1b. Remap legs & feet into constant Seiza pose
            void SetSeizaLegCurves(float ulFBVal)
            {
                RemapCurveAroundMean(clip, bLUL_FB, ulFBVal, legMotionScale, -0.98f, 0.50f);
                RemapCurveAroundMean(clip, bRUL_FB, ulFBVal, legMotionScale, -0.98f, 0.50f);
                RemapCurveAroundMean(clip, bLUL_IO, targetUpperLegIO, legMotionScale, -0.25f, 0.25f);
                RemapCurveAroundMean(clip, bRUL_IO, -targetUpperLegIO, legMotionScale, -0.25f, 0.25f);
                RemapCurveAroundMean(clip, bLUL_Tw, 0.03f, legMotionScale, -0.20f, 0.20f);
                RemapCurveAroundMean(clip, bRUL_Tw, -0.03f, legMotionScale, -0.20f, 0.20f);
                RemapCurveAroundMean(clip, bLLL_Str, targetLowerLegStretch, legMotionScale, -0.98f, -0.45f);
                RemapCurveAroundMean(clip, bRLL_Str, targetLowerLegStretch, legMotionScale, -0.98f, -0.45f);
                SetConstantCurve(clip, bLLL_Tw, 0f);
                SetConstantCurve(clip, bRLL_Tw, 0f);
                RemapCurveAroundMean(clip, bLF_UD, targetFootUD, legMotionScale, 0.40f, 1.00f);
                RemapCurveAroundMean(clip, bRF_UD, targetFootUD, legMotionScale, 0.40f, 1.00f);
                SetConstantCurve(clip, bLF_Tw, 0.04f);
                SetConstantCurve(clip, bRF_Tw, -0.04f);
                SetConstantCurve(clip, bLT_UD, targetToesUD);
                SetConstantCurve(clip, bRT_UD, targetToesUD);
            }
            SetSeizaLegCurves(targetUpperLegFB);

            // 2. Closed-loop Hips-Lock & Auto-Flat-Shin solver!
            //    Because Unity's RootT/RootQ represents Center-of-Mass (NOT Hips), rotating Spine counter-rotates Hips
            //    unless we solve RootQ & RootT per-frame so Hips rotation and Knee position stay 100% locked in world space!
            if (lockPelvis && rootQ.Count == 4 && bRootTx.HasValue && bRootTy.HasValue && bRootTz.HasValue && hips != null && lLower != null && rLower != null && lFoot != null)
            {
                Quaternion targetHipsRot = Quaternion.Euler(fixedRootPitchDeg, 0f, 0f);
                float hScale = Mathf.Max(0.1f, animator.humanScale);

                // Pass A: Lock Hips rotation on every frame (2 iterations -> < 0.01 deg error), then auto-level shin to 0 deg!
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int iter = 0; iter < 2; iter++)
                    {
                        var cRQx = AnimationUtility.GetEditorCurve(clip, rootQ["RootQ.x"]);
                        var cRQy = AnimationUtility.GetEditorCurve(clip, rootQ["RootQ.y"]);
                        var cRQz = AnimationUtility.GetEditorCurve(clip, rootQ["RootQ.z"]);
                        var cRQw = AnimationUtility.GetEditorCurve(clip, rootQ["RootQ.w"]);
                        var kRQx = new Keyframe[sampleTimes.Length]; var kRQy = new Keyframe[sampleTimes.Length];
                        var kRQz = new Keyframe[sampleTimes.Length]; var kRQw = new Keyframe[sampleTimes.Length];

                        var gH = PlayableGraph.Create("LockHipsRot"); gH.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var oH = AnimationPlayableOutput.Create(gH, "Anim", animator);
                        var pH = AnimationClipPlayable.Create(gH, clip); pH.SetApplyFootIK(false); pH.SetApplyPlayableIK(false);
                        oH.SetSourcePlayable(pH); gH.Play();

                        Quaternion prevQ = Quaternion.identity;
                        for (int i = 0; i < sampleTimes.Length; i++)
                        {
                            float t = sampleTimes[i]; pH.SetTime(t); gH.Evaluate(0f);
                            Quaternion curRQ = new Quaternion(cRQx.Evaluate(t), cRQy.Evaluate(t), cRQz.Evaluate(t), cRQw.Evaluate(t)).normalized;
                            Quaternion corr = targetHipsRot * Quaternion.Inverse(hips.rotation);
                            Quaternion nextQ = (corr * curRQ).normalized;
                            if (i > 0 && Quaternion.Dot(prevQ, nextQ) < 0f) nextQ = new Quaternion(-nextQ.x, -nextQ.y, -nextQ.z, -nextQ.w);
                            prevQ = nextQ;
                            kRQx[i] = new Keyframe(t, nextQ.x); kRQy[i] = new Keyframe(t, nextQ.y);
                            kRQz[i] = new Keyframe(t, nextQ.z); kRQw[i] = new Keyframe(t, nextQ.w);
                            if (newBodyRotAtTime != null && i < newBodyRotAtTime.Length) newBodyRotAtTime[i] = nextQ;
                        }
                        gH.Destroy();

                        SetSmoothCurve(clip, rootQ["RootQ.x"], kRQx); SetSmoothCurve(clip, rootQ["RootQ.y"], kRQy);
                        SetSmoothCurve(clip, rootQ["RootQ.z"], kRQz); SetSmoothCurve(clip, rootQ["RootQ.w"], kRQw);
                    }

                    // On pass 0, measure ShinEl at t=0 and auto-level UpperLegFB so shins lie DEAD FLAT (0.0 deg) on floor!
                    if (pass == 0)
                    {
                        var gS = PlayableGraph.Create("CheckShin"); gS.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var oS = AnimationPlayableOutput.Create(gS, "Anim", animator);
                        var pS = AnimationClipPlayable.Create(gS, clip); pS.SetApplyFootIK(false); pS.SetApplyPlayableIK(false);
                        oS.SetSourcePlayable(pS); gS.Play();
                        pS.SetTime(0f); gS.Evaluate(0f);
                        Vector3 shinDir = (lFoot.position - lLower.position).normalized;
                        float shinElDeg = Mathf.Asin(Mathf.Clamp(shinDir.y, -1f, 1f)) * Mathf.Rad2Deg;
                        gS.Destroy();
                        float adjustedUL = Mathf.Clamp(targetUpperLegFB - shinElDeg / 90f, -0.96f, 0.30f);
                        SetSeizaLegCurves(adjustedUL);
                    }
                }

                // Pass B: Lock Knee midpoint world position on EVERY frame (0.0 mm wobble!) + auto-ground lowest body mesh to y=0!
                for (int iter = 0; iter < 2; iter++)
                {
                    var cTx = AnimationUtility.GetEditorCurve(clip, bRootTx.Value);
                    var cTy = AnimationUtility.GetEditorCurve(clip, bRootTy.Value);
                    var cTz = AnimationUtility.GetEditorCurve(clip, bRootTz.Value);
                    var kTx = new Keyframe[sampleTimes.Length]; var kTy = new Keyframe[sampleTimes.Length]; var kTz = new Keyframe[sampleTimes.Length];

                    var gP = PlayableGraph.Create("LockKneePos"); gP.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var oP = AnimationPlayableOutput.Create(gP, "Anim", animator);
                    var pP = AnimationClipPlayable.Create(gP, clip); pP.SetApplyFootIK(false); pP.SetApplyPlayableIK(false);
                    oP.SetSourcePlayable(pP); gP.Play();

                    Vector3 targetKneeMid = Vector3.zero;
                    for (int i = 0; i < sampleTimes.Length; i++)
                    {
                        float t = sampleTimes[i]; pP.SetTime(t); gP.Evaluate(0f);
                        Vector3 km = (lLower.position + rLower.position) * 0.5f;
                        if (i == 0)
                        {
                            // Keep knees centered at x=0, z=km.z, and ground lowest mesh to y=0.000m on iter 0
                            float groundShiftY = 0f;
                            if (iter == 0)
                            {
                                float minY0 = float.MaxValue;
                                bodySmr.BakeMesh(tmpBake);
                                var l2w = bodySmr.transform.localToWorldMatrix;
                                foreach (var v in tmpBake.vertices) { float wy = l2w.MultiplyPoint3x4(v).y; if (wy < minY0) minY0 = wy; }
                                groundShiftY = -minY0;
                            }
                            targetKneeMid = new Vector3(0f, km.y + groundShiftY, km.z);
                        }
                        Vector3 errWorld = targetKneeMid - km;
                        kTx[i] = new Keyframe(t, cTx.Evaluate(t) + errWorld.x / hScale);
                        kTy[i] = new Keyframe(t, cTy.Evaluate(t) + errWorld.y / hScale);
                        kTz[i] = new Keyframe(t, cTz.Evaluate(t) + errWorld.z / hScale);
                    }
                    gP.Destroy();

                    SetSmoothCurve(clip, bRootTx.Value, kTx);
                    SetSmoothCurve(clip, bRootTy.Value, kTy);
                    SetSmoothCurve(clip, bRootTz.Value, kTz);
                }
            }
            else if (bRootTy.HasValue)
            {
                var cRootY = AnimationUtility.GetEditorCurve(clip, bRootTy.Value);
                if (cRootY != null && cRootY.keys.Length > 0)
                {
                    var preKeys = cRootY.keys;
                    float meanRY = 0f;
                    for (int i = 0; i < preKeys.Length; i++) meanRY += preKeys[i].value;
                    meanRY /= preKeys.Length;
                    for (int i = 0; i < preKeys.Length; i++)
                    {
                        preKeys[i].value = meanRY + (preKeys[i].value - meanRY) * legMotionScale;
                        preKeys[i].inTangent *= legMotionScale;
                        preKeys[i].outTangent *= legMotionScale;
                    }
                    cRootY.keys = preKeys;
                    AnimationUtility.SetEditorCurve(clip, bRootTy.Value, cRootY);

                    float globalMinMeshY = float.MaxValue;
                    var gG = PlayableGraph.Create("SeizaGround"); gG.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var oG = AnimationPlayableOutput.Create(gG, "Anim", animator);
                    var pG = AnimationClipPlayable.Create(gG, clip); pG.SetApplyFootIK(false); pG.SetApplyPlayableIK(false);
                    oG.SetSourcePlayable(pG); gG.Play();
                    for (int k = 0; k < 8; k++)
                    {
                        pG.SetTime((double)k / 8 * Mathf.Max(0.05f, clip.length));
                        gG.Evaluate(0f);
                        bodySmr.BakeMesh(tmpBake);
                        var l2w = bodySmr.transform.localToWorldMatrix;
                        foreach (var v in tmpBake.vertices)
                        {
                            float wy = l2w.MultiplyPoint3x4(v).y;
                            if (wy < globalMinMeshY) globalMinMeshY = wy;
                        }
                    }
                    gG.Destroy();

                    float hScale = Mathf.Max(0.1f, animator.humanScale);
                    float dRootY = -globalMinMeshY / hScale;
                    var keys = cRootY.keys;
                    for (int i = 0; i < keys.Length; i++) keys[i].value += dRootY;
                    cRootY.keys = keys;
                    AnimationUtility.SetEditorCurve(clip, bRootTy.Value, cRootY);
                }
            }

            // 3. Synchronize LeftFootQ/RightFootQ AND LeftFootT/RightFootT via closed-loop FK matching
            //    Using EXACT separate origBodyRotAtTime[i] and newBodyRotAtTime[i] so IK1 == IK0 to 0.0 deg!
            if (syncFootIK && origLFootWorld != null && lFootQ.Count == 4 && rFootQ.Count == 4 && lFoot != null && rFoot != null)
            {
                var fkLPos = new Vector3[sampleTimes.Length];
                var fkRPos = new Vector3[sampleTimes.Length];
                var newLQx = new Keyframe[sampleTimes.Length]; var newLQy = new Keyframe[sampleTimes.Length];
                var newLQz = new Keyframe[sampleTimes.Length]; var newLQw = new Keyframe[sampleTimes.Length];
                var newRQx = new Keyframe[sampleTimes.Length]; var newRQy = new Keyframe[sampleTimes.Length];
                var newRQz = new Keyframe[sampleTimes.Length]; var newRQw = new Keyframe[sampleTimes.Length];

                var g1 = PlayableGraph.Create("SeizaNewFK"); g1.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var o1 = AnimationPlayableOutput.Create(g1, "Anim", animator);
                var p1 = AnimationClipPlayable.Create(g1, clip); p1.SetApplyFootIK(false); p1.SetApplyPlayableIK(false);
                o1.SetSourcePlayable(p1); g1.Play();

                Quaternion prevL = Quaternion.identity, prevR = Quaternion.identity;
                for (int i = 0; i < sampleTimes.Length; i++)
                {
                    float t = sampleTimes[i]; p1.SetTime(t); g1.Evaluate(0f);
                    fkLPos[i] = lFoot.position; fkRPos[i] = rFoot.position;
                    Quaternion invNewB = Quaternion.Inverse(newBodyRotAtTime[i]);
                    Quaternion qL = ((invNewB * (lFoot.rotation * Quaternion.Inverse(origLFootWorld[i])) * origBodyRotAtTime[i]) * origLGoalQ[i]).normalized;
                    Quaternion qR = ((invNewB * (rFoot.rotation * Quaternion.Inverse(origRFootWorld[i])) * origBodyRotAtTime[i]) * origRGoalQ[i]).normalized;
                    if (i > 0 && Quaternion.Dot(prevL, qL) < 0f) qL = new Quaternion(-qL.x, -qL.y, -qL.z, -qL.w);
                    if (i > 0 && Quaternion.Dot(prevR, qR) < 0f) qR = new Quaternion(-qR.x, -qR.y, -qR.z, -qR.w);
                    prevL = qL; prevR = qR;
                    newLQx[i] = new Keyframe(t, qL.x); newLQy[i] = new Keyframe(t, qL.y);
                    newLQz[i] = new Keyframe(t, qL.z); newLQw[i] = new Keyframe(t, qL.w);
                    newRQx[i] = new Keyframe(t, qR.x); newRQy[i] = new Keyframe(t, qR.y);
                    newRQz[i] = new Keyframe(t, qR.z); newRQw[i] = new Keyframe(t, qR.w);
                }
                g1.Destroy();

                SetSmoothCurve(clip, lFootQ["LeftFootQ.x"], newLQx); SetSmoothCurve(clip, lFootQ["LeftFootQ.y"], newLQy);
                SetSmoothCurve(clip, lFootQ["LeftFootQ.z"], newLQz); SetSmoothCurve(clip, lFootQ["LeftFootQ.w"], newLQw);
                SetSmoothCurve(clip, rFootQ["RightFootQ.x"], newRQx); SetSmoothCurve(clip, rFootQ["RightFootQ.y"], newRQy);
                SetSmoothCurve(clip, rFootQ["RightFootQ.z"], newRQz); SetSmoothCurve(clip, rFootQ["RightFootQ.w"], newRQw);

                if (lFootT.Count == 3 && rFootT.Count == 3)
                {
                    float hScale = Mathf.Max(0.1f, animator.humanScale);
                    for (int iter = 0; iter < 6; iter++)
                    {
                        var cLTx = AnimationUtility.GetEditorCurve(clip, lFootT["LeftFootT.x"]);
                        var cLTy = AnimationUtility.GetEditorCurve(clip, lFootT["LeftFootT.y"]);
                        var cLTz = AnimationUtility.GetEditorCurve(clip, lFootT["LeftFootT.z"]);
                        var cRTx = AnimationUtility.GetEditorCurve(clip, rFootT["RightFootT.x"]);
                        var cRTy = AnimationUtility.GetEditorCurve(clip, rFootT["RightFootT.y"]);
                        var cRTz = AnimationUtility.GetEditorCurve(clip, rFootT["RightFootT.z"]);
                        var kLTx = new Keyframe[sampleTimes.Length]; var kLTy = new Keyframe[sampleTimes.Length]; var kLTz = new Keyframe[sampleTimes.Length];
                        var kRTx = new Keyframe[sampleTimes.Length]; var kRTy = new Keyframe[sampleTimes.Length]; var kRTz = new Keyframe[sampleTimes.Length];

                        var gIK = PlayableGraph.Create("SeizaSyncFootT"); gIK.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var oIK = AnimationPlayableOutput.Create(gIK, "Anim", animator);
                        var pIK = AnimationClipPlayable.Create(gIK, clip); pIK.SetApplyFootIK(true); pIK.SetApplyPlayableIK(false);
                        oIK.SetSourcePlayable(pIK); gIK.Play();
                        for (int i = 0; i < sampleTimes.Length; i++)
                        {
                            float t = sampleTimes[i]; pIK.SetTime(t); gIK.Evaluate(0f);
                            Quaternion invB = Quaternion.Inverse(newBodyRotAtTime[i]);
                            Vector3 errL = invB * (fkLPos[i] - lFoot.position) / hScale;
                            Vector3 errR = invB * (fkRPos[i] - rFoot.position) / hScale;
                            kLTx[i] = new Keyframe(t, cLTx.Evaluate(t) + errL.x);
                            kLTy[i] = new Keyframe(t, cLTy.Evaluate(t) + errL.y);
                            kLTz[i] = new Keyframe(t, cLTz.Evaluate(t) + errL.z);
                            kRTx[i] = new Keyframe(t, cRTx.Evaluate(t) + errR.x);
                            kRTy[i] = new Keyframe(t, cRTy.Evaluate(t) + errR.y);
                            kRTz[i] = new Keyframe(t, cRTz.Evaluate(t) + errR.z);
                        }
                        gIK.Destroy();

                        SetSmoothCurve(clip, lFootT["LeftFootT.x"], kLTx); SetSmoothCurve(clip, lFootT["LeftFootT.y"], kLTy); SetSmoothCurve(clip, lFootT["LeftFootT.z"], kLTz);
                        SetSmoothCurve(clip, rFootT["RightFootT.x"], kRTx); SetSmoothCurve(clip, rFootT["RightFootT.y"], kRTy); SetSmoothCurve(clip, rFootT["RightFootT.z"], kRTz);
                    }
                }
            }
        }

        /// <summary>
        /// Sweeps Hand Down-Up on v04 with SoftBody + VRMSpringBone active and measures exact clearance
        /// (in mm) between Left/Right Hand, MiddleProximal, MiddleIntermediate and the actual outer
        /// breast mesh surface (BakeMesh), plus SoftBody self-limb squish!
        /// </summary>
        public static void InspectPalmBreastContactBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string sourceFolder = GetArg(args, "-sourceFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived_v04");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var clips = LoadClipsSorted(sourceFolder);
                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var animator = GetSceneCharacterAnimator(out GameObject charGo);
                var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var springBones = charGo.GetComponentsInChildren<VRM.VRMSpringBone>(true);
                var bodySmr = FindBodySkinnedMesh(charGo);
                bodySmr.forceMatrixRecalculationPerRender = true;
                bodySmr.updateWhenOffscreen = true;

                foreach (var sb in springBones) { sb.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual; sb.Setup(force: true); }
                if (ctrl != null) { ctrl.EnsurePreset(); ctrl.ApplyBodyShape(); ctrl.SyncSpringBoneFromPreset(); ctrl.StepSoftBody(1f / 30f); }

                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                Transform lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform lMid  = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                Transform lMidI = animator.GetBoneTransform(HumanBodyBones.LeftMiddleIntermediate);
                Transform rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                Transform rMid  = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                Transform rMidI = animator.GetBoneTransform(HumanBodyBones.RightMiddleIntermediate);

                // Identify breast mesh vertex indices from BoneWeights (weighted to Breast_L / Breast_R) so we never confuse hand vertices with breast vertices!
                var mesh = bodySmr.sharedMesh;
                var bones = bodySmr.bones;
                var breastLBoneIds = new HashSet<int>();
                var breastRBoneIds = new HashSet<int>();
                var handLBoneIds = new HashSet<int>();
                var handRBoneIds = new HashSet<int>();
                if (ctrl != null && ctrl.breastLeft != null)
                {
                    var bLSet = new HashSet<Transform>(ctrl.breastLeft.GetComponentsInChildren<Transform>(true));
                    for (int bi = 0; bi < bones.Length; bi++) if (bones[bi] != null && bLSet.Contains(bones[bi])) breastLBoneIds.Add(bi);
                }
                if (ctrl != null && ctrl.breastRight != null)
                {
                    var bRSet = new HashSet<Transform>(ctrl.breastRight.GetComponentsInChildren<Transform>(true));
                    for (int bi = 0; bi < bones.Length; bi++) if (bones[bi] != null && bRSet.Contains(bones[bi])) breastRBoneIds.Add(bi);
                }
                if (lHand != null)
                {
                    var lSet = new HashSet<Transform>(lHand.GetComponentsInChildren<Transform>(true));
                    for (int bi = 0; bi < bones.Length; bi++) if (bones[bi] != null && lSet.Contains(bones[bi])) handLBoneIds.Add(bi);
                }
                if (rHand != null)
                {
                    var rSet = new HashSet<Transform>(rHand.GetComponentsInChildren<Transform>(true));
                    for (int bi = 0; bi < bones.Length; bi++) if (bones[bi] != null && rSet.Contains(bones[bi])) handRBoneIds.Add(bi);
                }

                var bws = mesh.boneWeights;
                var breastLVerts = new List<int>();
                var breastRVerts = new List<int>();
                var handLVerts = new List<int>();
                var handRVerts = new List<int>();
                for (int vi = 0; vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    bool IsIn(HashSet<int> s, float thr)
                    {
                        float w = 0f;
                        if (s.Contains(bw.boneIndex0)) w += bw.weight0;
                        if (s.Contains(bw.boneIndex1)) w += bw.weight1;
                        if (s.Contains(bw.boneIndex2)) w += bw.weight2;
                        if (s.Contains(bw.boneIndex3)) w += bw.weight3;
                        return w >= thr;
                    }
                    if (IsIn(breastLBoneIds, 0.35f)) breastLVerts.Add(vi);
                    if (IsIn(breastRBoneIds, 0.35f)) breastRVerts.Add(vi);
                    if (IsIn(handLBoneIds, 0.50f)) handLVerts.Add(vi);
                    if (IsIn(handRBoneIds, 0.50f)) handRVerts.Add(vi);
                }
                Debug.Log($"CONTACT_SETUP: BreastLVerts={breastLVerts.Count} BreastRVerts={breastRVerts.Count} HandLVerts={handLVerts.Count} HandRVerts={handRVerts.Count}");

                var tmpBake = new Mesh();
                var sampleClip = clips[0];
                float[] duTargets = new[] { 0.45f, 0.30f, 0.20f, 0.12f, 0.05f, -0.05f };

                foreach (float targetDU in duTargets)
                {
                    var clone = UnityEngine.Object.Instantiate(sampleClip);
                    // Keep Hand In-Out from v04 (-0.20), only sweep Hand Down-Up!
                    ApplyWristAdjustmentInMemory(clone, animator, targetDU, 0.65f, -0.40f, 0.85f, -0.20f, 0.40f, -0.45f, 0.15f, false);

                    var g = PlayableGraph.Create("ContactSweep");
                    g.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var o = AnimationPlayableOutput.Create(g, "Anim", animator);
                    var pl = AnimationClipPlayable.Create(g, clone);
                    pl.SetApplyFootIK(true); pl.SetApplyPlayableIK(false);
                    o.SetSourcePlayable(pl); g.Play();

                    pl.SetTime(0.0); g.Evaluate(0f);
                    if (ctrl != null) ctrl.ResetSimulationState();
                    for (int w = 0; w < 10; w++)
                    {
                        foreach (var sb in springBones) sb.ManualUpdate(1f / 30f);
                        if (ctrl != null) ctrl.StepSoftBody(1f / 30f);
                    }

                    bodySmr.BakeMesh(tmpBake);
                    var verts = tmpBake.vertices;
                    var l2w = bodySmr.transform.localToWorldMatrix;

                    // Compute outer breast surface X near palm/finger Y,Z and actual skin-to-skin overlap/gap!
                    // For left side (x < 0): breast center is near x ≈ -0.06, outer wall at x ≈ -0.11..-0.13.
                    // A hand vertex is INSIDE (penetrating) breast if at matching (y,z) within 1.5cm, hand.x > breastOuterX!
                    float minSkinGapMm = 999f;
                    float maxPenetrationMm = 0f;
                    int penCount = 0;
                    // Also check palm bone (Hand+MidProx)/2 and MidInterm X relative to breast outer X at same YZ
                    Vector3 palmBoneL = (lHand.position + lMid.position) * 0.5f;
                    Vector3 fingerBoneL = lMidI != null ? lMidI.position : lMid.position;

                    float breastOuterAtPalmX = 0f; bool foundPalmSlice = false;
                    float breastOuterAtFingerX = 0f; bool foundFingerSlice = false;

                    var bLWorld = new Vector3[breastLVerts.Count];
                    for (int i = 0; i < breastLVerts.Count; i++)
                    {
                        Vector3 bp = l2w.MultiplyPoint3x4(verts[breastLVerts[i]]);
                        bLWorld[i] = bp;
                        if (Mathf.Abs(bp.y - palmBoneL.y) < 0.025f && Mathf.Abs(bp.z - palmBoneL.z) < 0.025f)
                        {
                            if (!foundPalmSlice || bp.x < breastOuterAtPalmX) { breastOuterAtPalmX = bp.x; foundPalmSlice = true; }
                        }
                        if (Mathf.Abs(bp.y - fingerBoneL.y) < 0.025f && Mathf.Abs(bp.z - fingerBoneL.z) < 0.025f)
                        {
                            if (!foundFingerSlice || bp.x < breastOuterAtFingerX) { breastOuterAtFingerX = bp.x; foundFingerSlice = true; }
                        }
                    }

                    // Sample hand vertices against nearest breast vertices
                    int hStep = Mathf.Max(1, handLVerts.Count / 250);
                    int bStep = Mathf.Max(1, bLWorld.Length / 400);
                    for (int hi = 0; hi < handLVerts.Count; hi += hStep)
                    {
                        Vector3 hp = l2w.MultiplyPoint3x4(verts[handLVerts[hi]]);
                        float bestDist = 999f;
                        float localOuterX = 0f; bool hasSlice = false;
                        for (int bi = 0; bi < bLWorld.Length; bi += bStep)
                        {
                            Vector3 bp = bLWorld[bi];
                            float d = Vector3.Distance(hp, bp);
                            if (d < bestDist) bestDist = d;
                            if (Mathf.Abs(bp.y - hp.y) < 0.015f && Mathf.Abs(bp.z - hp.z) < 0.015f)
                            {
                                if (!hasSlice || bp.x < localOuterX) { localOuterX = bp.x; hasSlice = true; }
                            }
                        }
                        if (bestDist * 1000f < minSkinGapMm) minSkinGapMm = bestDist * 1000f;
                        if (hasSlice && hp.x > localOuterX && hp.x < -0.02f)
                        {
                            float pen = (hp.x - localOuterX) * 1000f;
                            if (pen > maxPenetrationMm) maxPenetrationMm = pen;
                            if (pen > 1.0f) penCount++;
                        }
                    }

                    float palmGapMm = foundPalmSlice ? (breastOuterAtPalmX - palmBoneL.x) * 1000f : 999f;
                    float fingerGapMm = foundFingerSlice ? (breastOuterAtFingerX - fingerBoneL.x) * 1000f : 999f;
                    float squishL = ctrl != null ? ctrl.LastLeftSquish : 0f;

                    Debug.Log($"CONTACT_SWEEP[HD={targetDU:+0.00;-0.00}]: MinSkinDist={minSkinGapMm:F1}mm MaxPen={maxPenetrationMm:F1}mm(pts={penCount}) | PalmBoneToOuterX={palmGapMm:+0.0;-0.0}mm FingerBoneToOuterX={fingerGapMm:+0.0;-0.0}mm | SquishL={squishL:F3}");

                    g.Destroy();
                    UnityEngine.Object.DestroyImmediate(clone);
                }

                UnityEngine.Object.DestroyImmediate(tmpBake);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("CONTACT_SWEEP_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Closed-loop 3-DOF arm adjustment (Arm Down-Up, Arm Front-Back, Forearm Stretch) per side:
        /// takes clips from -curFolder (e.g., v03 with dorsiflexed wrists) and solves smooth constant
        /// arm-muscle offsets per clip so Left & Right palm centers match -refFolder (e.g., v02 before wrist fix)
        /// within millimeters, while preserving natural dorsiflexed wrists and syncing Hand IK goals.
        /// </summary>
        public static void DeriveArmPalmMatchBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string refFolder = GetArg(args, "-refFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived_v02");
                string curFolder = GetArg(args, "-sourceFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived_v03");
                string outputFolder = GetArg(args, "-outputFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived_v04");
                string stripSuffix = GetArg(args, "-stripSuffix", "_v03");
                string suffix = GetArg(args, "-suffix", "_v04");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var refClips = LoadClipsSorted(refFolder);
                var curClips = LoadClipsSorted(curFolder);
                int count = Mathf.Min(refClips.Count, curClips.Count);
                if (count == 0) throw new InvalidOperationException("No paired clips found for DeriveArmPalmMatchBatch.");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var animator = GetSceneCharacterAnimator(out _);
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                Transform lLow = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform lMid = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                Transform lMidI = animator.GetBoneTransform(HumanBodyBones.LeftMiddleIntermediate);
                Transform rLow = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                Transform rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                Transform rMid = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                Transform rMidI = animator.GetBoneTransform(HumanBodyBones.RightMiddleIntermediate);

                Vector3 PalmOf(Transform h, Transform m, Transform mi)
                {
                    if (mi != null) return h.position * 0.35f + m.position * 0.45f + mi.position * 0.20f;
                    return (h.position + m.position) * 0.5f;
                }

                void SampleMeanPalms(AnimationClip clip, out Vector3 meanL, out Vector3 meanR, out Vector3 meanElbowL, out Vector3 meanElbowR)
                {
                    var g = PlayableGraph.Create("MeanPalm");
                    g.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var o = AnimationPlayableOutput.Create(g, "Anim", animator);
                    var pl = AnimationClipPlayable.Create(g, clip);
                    pl.SetApplyFootIK(true); pl.SetApplyPlayableIK(false);
                    o.SetSourcePlayable(pl); g.Play();

                    int samples = 8;
                    float len = Mathf.Max(0.05f, clip.length);
                    meanL = meanR = meanElbowL = meanElbowR = Vector3.zero;
                    for (int k = 0; k < samples; k++)
                    {
                        pl.SetTime((double)k / samples * len);
                        g.Evaluate(0f);
                        meanL += PalmOf(lHand, lMid, lMidI);
                        meanR += PalmOf(rHand, rMid, rMidI);
                        meanElbowL += lLow.position;
                        meanElbowR += rLow.position;
                    }
                    meanL /= samples; meanR /= samples;
                    meanElbowL /= samples; meanElbowR /= samples;
                    g.Destroy();
                }

                void SolveSideOffsets(AnimationClip baseClip, bool isLeft, Vector3 targetPalm, out float dDU, out float dFB, out float dFS)
                {
                    string pfx = isLeft ? "Left " : "Right ";
                    string mDU = pfx + "Arm Down-Up";
                    string mFB = pfx + "Arm Front-Back";
                    string mFS = pfx + "Forearm Stretch";

                    dDU = 0f; dFB = 0f; dFS = 0f;
                    const float eps = 0.04f;
                    const float damp = 0.002f; // tiny Tikhonov damping for stability

                    for (int iter = 0; iter < 5; iter++)
                    {
                        var cur = UnityEngine.Object.Instantiate(baseClip);
                        OffsetSingleMuscle(cur, mDU, dDU);
                        OffsetSingleMuscle(cur, mFB, dFB);
                        OffsetSingleMuscle(cur, mFS, dFS);
                        SampleMeanPalms(cur, out var pL0, out var pR0, out _, out _);
                        Vector3 p0 = isLeft ? pL0 : pR0;
                        Vector3 err = targetPalm - p0;
                        UnityEngine.Object.DestroyImmediate(cur);

                        if (err.magnitude < 0.001f) break;

                        Vector3[] cols = new Vector3[3];
                        string[] names = new[] { mDU, mFB, mFS };
                        float[] curVals = new[] { dDU, dFB, dFS };
                        for (int c = 0; c < 3; c++)
                        {
                            var pert = UnityEngine.Object.Instantiate(baseClip);
                            OffsetSingleMuscle(pert, mDU, dDU + (c == 0 ? eps : 0f));
                            OffsetSingleMuscle(pert, mFB, dFB + (c == 1 ? eps : 0f));
                            OffsetSingleMuscle(pert, mFS, dFS + (c == 2 ? eps : 0f));
                            SampleMeanPalms(pert, out var pLp, out var pRp, out _, out _);
                            cols[c] = ((isLeft ? pLp : pRp) - p0) / eps;
                            UnityEngine.Object.DestroyImmediate(pert);
                        }

                        // Solve (J^T J + damp I) step = J^T err (3x3 Gaussian elimination)
                        double[,] A = new double[3, 4];
                        for (int r = 0; r < 3; r++)
                        {
                            for (int c = 0; c < 3; c++)
                                A[r, c] = Vector3.Dot(cols[r], cols[c]) + (r == c ? damp : 0.0);
                            A[r, 3] = Vector3.Dot(cols[r], err);
                        }
                        double[] step = Solve3x3(A);
                        dDU = Mathf.Clamp(dDU + (float)step[0], -0.35f, 0.35f);
                        dFB = Mathf.Clamp(dFB + (float)step[1], -0.30f, 0.30f);
                        dFS = Mathf.Clamp(dFS + (float)step[2], -0.35f, 0.35f);
                    }
                }

                EnsureAssetFolder(outputFolder);
                var derivedPaths = new List<string>();

                for (int i = 0; i < count; i++)
                {
                    var refClip = refClips[i];
                    var srcClip = curClips[i];

                    SampleMeanPalms(refClip, out var refPL, out var refPR, out var refEL, out var refER);
                    SampleMeanPalms(srcClip, out var curPL, out var curPR, out _, out _);

                    SolveSideOffsets(srcClip, true,  refPL, out float lDU, out float lFB, out float lFS);
                    SolveSideOffsets(srcClip, false, refPR, out float rDU, out float rFB, out float rFS);

                    string baseName = (!string.IsNullOrEmpty(stripSuffix) && srcClip.name.EndsWith(stripSuffix, StringComparison.OrdinalIgnoreCase))
                        ? srcClip.name.Substring(0, srcClip.name.Length - stripSuffix.Length)
                        : srcClip.name;
                    string outName = baseName + suffix;
                    string outPath = $"{outputFolder}/{outName}.anim";

                    var derived = UnityEngine.Object.Instantiate(srcClip);
                    derived.name = outName;

                    // Capture original FK hands for HandT/HandQ IK sync before editing arm muscles
                    OffsetSingleMuscle(derived, "Left Arm Down-Up", lDU);
                    OffsetSingleMuscle(derived, "Left Arm Front-Back", lFB);
                    OffsetSingleMuscle(derived, "Left Forearm Stretch", lFS);
                    OffsetSingleMuscle(derived, "Right Arm Down-Up", rDU);
                    OffsetSingleMuscle(derived, "Right Arm Front-Back", rFB);
                    OffsetSingleMuscle(derived, "Right Forearm Stretch", rFS);

                    // Keep Hand IK goal positions/rotations consistent with the adjusted FK arms
                    SyncHandIKFromFK(srcClip, derived, animator);

                    if (AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath) != null)
                        AssetDatabase.DeleteAsset(outPath);
                    AssetDatabase.CreateAsset(derived, outPath);
                    derivedPaths.Add(outPath);

                    var saved = AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);
                    SampleMeanPalms(saved, out var outPL, out var outPR, out var outEL, out var outER);
                    Vector3 errL = (outPL - refPL) * 100f;
                    Vector3 errR = (outPR - refPR) * 100f;
                    Vector3 dElbL = (outEL - refEL) * 100f;
                    Debug.Log($"PALM_MATCH[{i + 1}/{count} {outName}]: L_dArm(DU={lDU:+0.000;-0.000},FB={lFB:+0.000;-0.000},FS={lFS:+0.000;-0.000}) R_dArm(DU={rDU:+0.000;-0.000},FB={rFB:+0.000;-0.000},FS={rFS:+0.000;-0.000}) | ResidualCm L=({errL.x:+0.00;-0.00},{errL.y:+0.00;-0.00},{errL.z:+0.00;-0.00}) R=({errR.x:+0.00;-0.00},{errR.y:+0.00;-0.00},{errR.z:+0.00;-0.00}) | L_dElbowCm=({dElbL.x:+0.0;-0.0},{dElbL.y:+0.0;-0.0},{dElbL.z:+0.0;-0.0})");
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                string json = "{"
                    + $"\"ref_folder\":\"{refFolder}\","
                    + $"\"source_folder\":\"{curFolder}\","
                    + $"\"output_folder\":\"{outputFolder}\","
                    + $"\"derived_count\":{derivedPaths.Count},"
                    + $"\"derived_paths\":[{string.Join(",", derivedPaths.Select(p => $"\"{p}\""))}]"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("PALM_MATCH_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private static double[] Solve3x3(double[,] a)
        {
            for (int i = 0; i < 3; i++)
            {
                int pivot = i;
                for (int r = i + 1; r < 3; r++)
                    if (Math.Abs(a[r, i]) > Math.Abs(a[pivot, i])) pivot = r;
                for (int c = i; c < 4; c++) { double tmp = a[i, c]; a[i, c] = a[pivot, c]; a[pivot, c] = tmp; }
                double diag = Math.Abs(a[i, i]) > 1e-12 ? a[i, i] : 1e-12;
                for (int c = i; c < 4; c++) a[i, c] /= diag;
                for (int r = 0; r < 3; r++)
                {
                    if (r == i) continue;
                    double f = a[r, i];
                    for (int c = i; c < 4; c++) a[r, c] -= f * a[i, c];
                }
            }
            return new[] { a[0, 3], a[1, 3], a[2, 3] };
        }

        private static void SyncHandIKFromFK(AnimationClip origClip, AnimationClip newClip, Animator animator)
        {
            var bindings = AnimationUtility.GetCurveBindings(newClip);
            var lT = new Dictionary<string, EditorCurveBinding>();
            var rT = new Dictionary<string, EditorCurveBinding>();
            var lQ = new Dictionary<string, EditorCurveBinding>();
            var rQ = new Dictionary<string, EditorCurveBinding>();
            var rootQ = new Dictionary<string, EditorCurveBinding>();
            foreach (var b in bindings)
            {
                if (b.propertyName.StartsWith("LeftHandT.", StringComparison.Ordinal)) lT[b.propertyName] = b;
                else if (b.propertyName.StartsWith("RightHandT.", StringComparison.Ordinal)) rT[b.propertyName] = b;
                else if (b.propertyName.StartsWith("LeftHandQ.", StringComparison.Ordinal)) lQ[b.propertyName] = b;
                else if (b.propertyName.StartsWith("RightHandQ.", StringComparison.Ordinal)) rQ[b.propertyName] = b;
                else if (b.propertyName.StartsWith("RootQ.", StringComparison.Ordinal)) rootQ[b.propertyName] = b;
            }
            Transform lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (lT.Count < 3 || rT.Count < 3 || lQ.Count < 4 || rQ.Count < 4 || lHand == null || rHand == null) return;

            var refCurve = AnimationUtility.GetEditorCurve(newClip, lT["LeftHandT.x"]);
            float[] times = refCurve.keys.Select(k => k.time).ToArray();
            float hScale = Mathf.Max(0.1f, animator.humanScale);

            var origLPos = new Vector3[times.Length]; var origRPos = new Vector3[times.Length];
            var origLRot = new Quaternion[times.Length]; var origRRot = new Quaternion[times.Length];
            var bodyRots = new Quaternion[times.Length];

            AnimationCurve cRootQx = rootQ.ContainsKey("RootQ.x") ? AnimationUtility.GetEditorCurve(origClip, rootQ["RootQ.x"]) : null;
            AnimationCurve cRootQy = rootQ.ContainsKey("RootQ.y") ? AnimationUtility.GetEditorCurve(origClip, rootQ["RootQ.y"]) : null;
            AnimationCurve cRootQz = rootQ.ContainsKey("RootQ.z") ? AnimationUtility.GetEditorCurve(origClip, rootQ["RootQ.z"]) : null;
            AnimationCurve cRootQw = rootQ.ContainsKey("RootQ.w") ? AnimationUtility.GetEditorCurve(origClip, rootQ["RootQ.w"]) : null;

            var g0 = PlayableGraph.Create("SyncHandOrig"); g0.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var o0 = AnimationPlayableOutput.Create(g0, "Anim", animator);
            var p0 = AnimationClipPlayable.Create(g0, origClip); p0.SetApplyFootIK(false); p0.SetApplyPlayableIK(false);
            o0.SetSourcePlayable(p0); g0.Play();
            for (int i = 0; i < times.Length; i++)
            {
                float t = times[i]; p0.SetTime(t); g0.Evaluate(0f);
                origLPos[i] = lHand.position; origRPos[i] = rHand.position;
                origLRot[i] = lHand.rotation; origRRot[i] = rHand.rotation;
                bodyRots[i] = (cRootQx != null && cRootQy != null && cRootQz != null && cRootQw != null)
                    ? new Quaternion(cRootQx.Evaluate(t), cRootQy.Evaluate(t), cRootQz.Evaluate(t), cRootQw.Evaluate(t)).normalized
                    : Quaternion.identity;
            }
            g0.Destroy();

            var cLTx = AnimationUtility.GetEditorCurve(origClip, lT["LeftHandT.x"]);
            var cLTy = AnimationUtility.GetEditorCurve(origClip, lT["LeftHandT.y"]);
            var cLTz = AnimationUtility.GetEditorCurve(origClip, lT["LeftHandT.z"]);
            var cRTx = AnimationUtility.GetEditorCurve(origClip, rT["RightHandT.x"]);
            var cRTy = AnimationUtility.GetEditorCurve(origClip, rT["RightHandT.y"]);
            var cRTz = AnimationUtility.GetEditorCurve(origClip, rT["RightHandT.z"]);
            var cLQx = AnimationUtility.GetEditorCurve(origClip, lQ["LeftHandQ.x"]);
            var cLQy = AnimationUtility.GetEditorCurve(origClip, lQ["LeftHandQ.y"]);
            var cLQz = AnimationUtility.GetEditorCurve(origClip, lQ["LeftHandQ.z"]);
            var cLQw = AnimationUtility.GetEditorCurve(origClip, lQ["LeftHandQ.w"]);
            var cRQx = AnimationUtility.GetEditorCurve(origClip, rQ["RightHandQ.x"]);
            var cRQy = AnimationUtility.GetEditorCurve(origClip, rQ["RightHandQ.y"]);
            var cRQz = AnimationUtility.GetEditorCurve(origClip, rQ["RightHandQ.z"]);
            var cRQw = AnimationUtility.GetEditorCurve(origClip, rQ["RightHandQ.w"]);

            var kLTx = new Keyframe[times.Length]; var kLTy = new Keyframe[times.Length]; var kLTz = new Keyframe[times.Length];
            var kRTx = new Keyframe[times.Length]; var kRTy = new Keyframe[times.Length]; var kRTz = new Keyframe[times.Length];
            var kLQx = new Keyframe[times.Length]; var kLQy = new Keyframe[times.Length]; var kLQz = new Keyframe[times.Length]; var kLQw = new Keyframe[times.Length];
            var kRQx = new Keyframe[times.Length]; var kRQy = new Keyframe[times.Length]; var kRQz = new Keyframe[times.Length]; var kRQw = new Keyframe[times.Length];

            var g1 = PlayableGraph.Create("SyncHandNew"); g1.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var o1 = AnimationPlayableOutput.Create(g1, "Anim", animator);
            var p1 = AnimationClipPlayable.Create(g1, newClip); p1.SetApplyFootIK(false); p1.SetApplyPlayableIK(false);
            o1.SetSourcePlayable(p1); g1.Play();

            Quaternion prevL = Quaternion.identity, prevR = Quaternion.identity;
            for (int i = 0; i < times.Length; i++)
            {
                float t = times[i]; p1.SetTime(t); g1.Evaluate(0f);
                Quaternion invB = Quaternion.Inverse(bodyRots[i]);
                Vector3 dLT = invB * (lHand.position - origLPos[i]) / hScale;
                Vector3 dRT = invB * (rHand.position - origRPos[i]) / hScale;
                kLTx[i] = new Keyframe(t, cLTx.Evaluate(t) + dLT.x);
                kLTy[i] = new Keyframe(t, cLTy.Evaluate(t) + dLT.y);
                kLTz[i] = new Keyframe(t, cLTz.Evaluate(t) + dLT.z);
                kRTx[i] = new Keyframe(t, cRTx.Evaluate(t) + dRT.x);
                kRTy[i] = new Keyframe(t, cRTy.Evaluate(t) + dRT.y);
                kRTz[i] = new Keyframe(t, cRTz.Evaluate(t) + dRT.z);

                Quaternion oLQ = new Quaternion(cLQx.Evaluate(t), cLQy.Evaluate(t), cLQz.Evaluate(t), cLQw.Evaluate(t)).normalized;
                Quaternion oRQ = new Quaternion(cRQx.Evaluate(t), cRQy.Evaluate(t), cRQz.Evaluate(t), cRQw.Evaluate(t)).normalized;
                Quaternion qL = ((invB * (lHand.rotation * Quaternion.Inverse(origLRot[i])) * bodyRots[i]) * oLQ).normalized;
                Quaternion qR = ((invB * (rHand.rotation * Quaternion.Inverse(origRRot[i])) * bodyRots[i]) * oRQ).normalized;
                if (i > 0 && Quaternion.Dot(prevL, qL) < 0f) qL = new Quaternion(-qL.x, -qL.y, -qL.z, -qL.w);
                if (i > 0 && Quaternion.Dot(prevR, qR) < 0f) qR = new Quaternion(-qR.x, -qR.y, -qR.z, -qR.w);
                prevL = qL; prevR = qR;
                kLQx[i] = new Keyframe(t, qL.x); kLQy[i] = new Keyframe(t, qL.y); kLQz[i] = new Keyframe(t, qL.z); kLQw[i] = new Keyframe(t, qL.w);
                kRQx[i] = new Keyframe(t, qR.x); kRQy[i] = new Keyframe(t, qR.y); kRQz[i] = new Keyframe(t, qR.z); kRQw[i] = new Keyframe(t, qR.w);
            }
            g1.Destroy();

            SetSmoothCurve(newClip, lT["LeftHandT.x"], kLTx); SetSmoothCurve(newClip, lT["LeftHandT.y"], kLTy); SetSmoothCurve(newClip, lT["LeftHandT.z"], kLTz);
            SetSmoothCurve(newClip, rT["RightHandT.x"], kRTx); SetSmoothCurve(newClip, rT["RightHandT.y"], kRTy); SetSmoothCurve(newClip, rT["RightHandT.z"], kRTz);
            SetSmoothCurve(newClip, lQ["LeftHandQ.x"], kLQx); SetSmoothCurve(newClip, lQ["LeftHandQ.y"], kLQy); SetSmoothCurve(newClip, lQ["LeftHandQ.z"], kLQz); SetSmoothCurve(newClip, lQ["LeftHandQ.w"], kLQw);
            SetSmoothCurve(newClip, rQ["RightHandQ.x"], kRQx); SetSmoothCurve(newClip, rQ["RightHandQ.y"], kRQy); SetSmoothCurve(newClip, rQ["RightHandQ.z"], kRQz); SetSmoothCurve(newClip, rQ["RightHandQ.w"], kRQw);
        }

        private static void OffsetSingleMuscle(AnimationClip clip, string muscleProp, float delta)
        {
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (b.propertyName == muscleProp)
                {
                    var c = AnimationUtility.GetEditorCurve(clip, b);
                    if (c == null) return;
                    var keys = c.keys;
                    for (int i = 0; i < keys.Length; i++) keys[i].value += delta;
                    c.keys = keys;
                    AnimationUtility.SetEditorCurve(clip, b, c);
                    return;
                }
            }
        }

        /// <summary>
        /// Batchmode diagnostic entry point for wrists: measures exact signed wrist dorsiflexion (+deg = dorsal, -deg = palmar)
        /// and radial/ulnar deviation (+deg = thumb side, -deg = pinky side), palm facing direction, and sweeps
        /// Hand Down-Up and Hand In-Out on Milltina.
        /// </summary>
        public static void InspectWristDiagnosticsBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string sourceFolder = GetArg(args, "-sourceFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived_v02");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var clips = LoadClipsSorted(sourceFolder);
                if (clips.Count == 0)
                    throw new InvalidOperationException($"No AnimationClips found in '{sourceFolder}'.");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                    throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var animator = GetSceneCharacterAnimator(out GameObject charGo);
                int mHD = Array.IndexOf(HumanTrait.MuscleName, "Left Hand Down-Up");
                int mHI = Array.IndexOf(HumanTrait.MuscleName, "Left Hand In-Out");
                int mFT = Array.IndexOf(HumanTrait.MuscleName, "Left Forearm Twist In-Out");
                Debug.Log($"WRIST_DIAG_LIMITS: HandDownUp=[{HumanTrait.GetMuscleDefaultMin(mHD):F1}..{HumanTrait.GetMuscleDefaultMax(mHD):F1}] HandInOut=[{HumanTrait.GetMuscleDefaultMin(mHI):F1}..{HumanTrait.GetMuscleDefaultMax(mHI):F1}] ForearmTwist=[{HumanTrait.GetMuscleDefaultMin(mFT):F1}..{HumanTrait.GetMuscleDefaultMax(mFT):F1}]");

                // Calibrate hand-local dorsal/palm & radial/ulnar axes from Milltina's T/A rest pose!
                // In Milltina rest pose: arms extend along -X (Left) and +X (Right), palms face -Y (down) or slightly inward,
                // thumbs point toward +Z (forward), pinkies toward -Z (back).
                Transform lLow = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform lMid = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                Transform lIdx = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                Transform lLit = animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);

                Transform rLow = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                Transform rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                Transform rMid = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                Transform rIdx = animator.GetBoneTransform(HumanBodyBones.RightIndexProximal);
                Transform rLit = animator.GetBoneTransform(HumanBodyBones.RightLittleProximal);

                // Compute exact local basis on LowerArm at rest pose so dorsiflexion (+back of hand) and radial (+thumb) signs are exact!
                Vector3 lRestForearm = (lHand.position - lLow.position).normalized;
                Vector3 lRestRadial  = (lIdx.position - lLit.position).normalized; // Little -> Index = thumb side (+Z in rest)
                Vector3 lRestDorsal  = Vector3.Cross(lRestForearm, lRestRadial).normalized;
                if (lRestDorsal.y < 0f) lRestDorsal = -lRestDorsal; // Back of hand faces UP (+Y) in T-pose!
                Vector3 lLocalDorsal = lLow.InverseTransformDirection(lRestDorsal).normalized;
                Vector3 lLocalRadial = lLow.InverseTransformDirection(lRestRadial).normalized;
                Vector3 lLocalFore   = lLow.InverseTransformDirection(lRestForearm).normalized;

                Vector3 rRestForearm = (rHand.position - rLow.position).normalized;
                Vector3 rRestRadial  = (rIdx.position - rLit.position).normalized;
                Vector3 rRestDorsal  = Vector3.Cross(rRestForearm, rRestRadial).normalized;
                if (rRestDorsal.y < 0f) rRestDorsal = -rRestDorsal;
                Vector3 rLocalDorsal = rLow.InverseTransformDirection(rRestDorsal).normalized;
                Vector3 rLocalRadial = rLow.InverseTransformDirection(rRestRadial).normalized;
                Vector3 rLocalFore   = rLow.InverseTransformDirection(rRestForearm).normalized;

                void MeasureWrist(string tag)
                {
                    Vector3 lHandDir = (lMid.position - lHand.position).normalized;
                    Vector3 lF = lLow.TransformDirection(lLocalFore).normalized;
                    Vector3 lD = lLow.TransformDirection(lLocalDorsal).normalized;
                    Vector3 lR = lLow.TransformDirection(lLocalRadial).normalized;
                    float lDorsiDeg = Mathf.Atan2(Vector3.Dot(lHandDir, lD), Vector3.Dot(lHandDir, lF)) * Mathf.Rad2Deg;
                    float lRadDeg   = Mathf.Atan2(Vector3.Dot(lHandDir, lR), Vector3.Dot(lHandDir, lF)) * Mathf.Rad2Deg;

                    Vector3 rHandDir = (rMid.position - rHand.position).normalized;
                    Vector3 rF = rLow.TransformDirection(rLocalFore).normalized;
                    Vector3 rD = rLow.TransformDirection(rLocalDorsal).normalized;
                    Vector3 rR = rLow.TransformDirection(rLocalRadial).normalized;
                    float rDorsiDeg = Mathf.Atan2(Vector3.Dot(rHandDir, rD), Vector3.Dot(rHandDir, rF)) * Mathf.Rad2Deg;
                    float rRadDeg   = Mathf.Atan2(Vector3.Dot(rHandDir, rR), Vector3.Dot(rHandDir, rF)) * Mathf.Rad2Deg;

                    // Also compute actual palm normal in world space (opposite of back of hand)
                    Vector3 lPalm = Vector3.Cross((lIdx.position - lHand.position), (lLit.position - lHand.position)).normalized;
                    if (Vector3.Dot(lPalm, lD) > 0f) lPalm = -lPalm;
                    Debug.Log($"WRIST_DIAG[{tag}]: L_Dorsi={lDorsiDeg:+0.0;-0.0}deg L_Radial={lRadDeg:+0.0;-0.0}deg | R_Dorsi={rDorsiDeg:+0.0;-0.0}deg R_Radial={rRadDeg:+0.0;-0.0}deg | L_HandPos=({lHand.position.x:F3},{lHand.position.y:F3},{lHand.position.z:F3}) L_Palm=({lPalm.x:+0.00;-0.00},{lPalm.y:+0.00;-0.00},{lPalm.z:+0.00;-0.00})");
                }

                MeasureWrist("REST_POSE");

                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                // Measure all 4 clips at t=0 and t=mid
                foreach (var clip in clips)
                {
                    var graph = PlayableGraph.Create("WristDiag");
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var output = AnimationPlayableOutput.Create(graph, "Anim", animator);
                    var play = AnimationClipPlayable.Create(graph, clip);
                    play.SetApplyFootIK(true);
                    play.SetApplyPlayableIK(false);
                    output.SetSourcePlayable(play);
                    graph.Play();

                    play.SetTime(0.0); graph.Evaluate(0f); MeasureWrist($"{clip.name}_t0");
                    play.SetTime(clip.length * 0.5); graph.Evaluate(0f); MeasureWrist($"{clip.name}_tMid");
                    graph.Destroy();
                }

                // Sweep Hand Down-Up and Hand In-Out on clip 0 (t=0)
                var sampleClip = clips[0];
                (float hd, float hi, string lbl)[] sweeps = new[]
                {
                    (-0.25f, -1.05f, "ORIG(-0.25,-1.05)"),
                    ( 0.00f, -1.05f, "HD=0.00,HI=-1.05"),
                    (+0.35f, -1.05f, "HD=+0.35,HI=-1.05"),
                    (+0.50f, -1.05f, "HD=+0.50,HI=-1.05"),
                    (+0.35f, -0.35f, "HD=+0.35,HI=-0.35"),
                    (+0.45f, -0.20f, "HD=+0.45,HI=-0.20"),
                    (+0.50f,  0.00f, "HD=+0.50,HI=0.00"),
                    (+0.35f, +0.20f, "HD=+0.35,HI=+0.20"),
                    (-0.35f, -0.20f, "HD=-0.35,HI=-0.20")
                };
                foreach (var sw in sweeps)
                {
                    var clone = UnityEngine.Object.Instantiate(sampleClip);
                    ApplyWristAdjustmentInMemory(clone, animator, sw.hd, 0f, -1f, 1f, sw.hi, 0f, -1f, 1f, false);
                    var graph = PlayableGraph.Create("WristSweep");
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var output = AnimationPlayableOutput.Create(graph, "Anim", animator);
                    var play = AnimationClipPlayable.Create(graph, clone);
                    play.SetApplyFootIK(true);
                    play.SetApplyPlayableIK(false);
                    output.SetSourcePlayable(play);
                    graph.Play();

                    play.SetTime(0.0); graph.Evaluate(0f);
                    MeasureWrist($"SWEEP_{sw.lbl}");
                    graph.Destroy();
                    UnityEngine.Object.DestroyImmediate(clone);
                }

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("WRIST_DIAG_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Batchmode derivation entry point for wrists: duplicates clips from -sourceFolder into -outputFolder
        /// with suffix -suffix, remaps Left/Right Hand Down-Up (dorsiflexion) and Left/Right Hand In-Out
        /// (radial/ulnar deviation), synchronizes LeftHandQ/RightHandQ IK goal curves, and logs verified wrist angles.
        /// </summary>
        public static void DeriveWristAdjustedClipsBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-previewScene", DefaultScenePath);
                string sourceFolder = GetArg(args, "-sourceFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived_v02");
                string outputFolder = GetArg(args, "-outputFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived_v03");
                string suffix = GetArg(args, "-suffix", "_wristFix_v03");
                string stripSuffix = GetArg(args, "-stripSuffix", "_ankleFix_v02");

                float handDUTarget = float.Parse(GetArg(args, "-handDUTarget", "0.35"), CultureInfo.InvariantCulture);
                float handDUScale  = float.Parse(GetArg(args, "-handDUScale", "0.65"), CultureInfo.InvariantCulture);
                float handDUMin    = float.Parse(GetArg(args, "-handDUMin", "-0.10"), CultureInfo.InvariantCulture);
                float handDUMax    = float.Parse(GetArg(args, "-handDUMax", "0.85"), CultureInfo.InvariantCulture);

                float handIOTarget = float.Parse(GetArg(args, "-handIOTarget", "-0.25"), CultureInfo.InvariantCulture);
                float handIOScale  = float.Parse(GetArg(args, "-handIOScale", "0.50"), CultureInfo.InvariantCulture);
                float handIOMin    = float.Parse(GetArg(args, "-handIOMin", "-0.55"), CultureInfo.InvariantCulture);
                float handIOMax    = float.Parse(GetArg(args, "-handIOMax", "0.35"), CultureInfo.InvariantCulture);
                bool syncHandIK    = !string.Equals(GetArg(args, "-syncHandIK", "true"), "false", StringComparison.OrdinalIgnoreCase);

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var clips = LoadClipsSorted(sourceFolder);
                if (clips.Count == 0)
                    throw new InvalidOperationException($"No AnimationClips found in '{sourceFolder}'.");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                    throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var animator = GetSceneCharacterAnimator(out _);
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                EnsureAssetFolder(outputFolder);
                var derivedPaths = new List<string>();

                foreach (var srcClip in clips)
                {
                    string baseName = (!string.IsNullOrEmpty(stripSuffix) && srcClip.name.EndsWith(stripSuffix, StringComparison.OrdinalIgnoreCase))
                        ? srcClip.name.Substring(0, srcClip.name.Length - stripSuffix.Length)
                        : srcClip.name;
                    string outName = baseName + suffix;
                    string outPath = $"{outputFolder}/{outName}.anim";

                    var derived = UnityEngine.Object.Instantiate(srcClip);
                    derived.name = outName;

                    ApplyWristAdjustmentInMemory(
                        derived, animator,
                        handDUTarget, handDUScale, handDUMin, handDUMax,
                        handIOTarget, handIOScale, handIOMin, handIOMax,
                        syncHandIK);

                    if (AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath) != null)
                        AssetDatabase.DeleteAsset(outPath);
                    AssetDatabase.CreateAsset(derived, outPath);
                    derivedPaths.Add(outPath);
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                string json = "{"
                    + $"\"source_folder\":\"{sourceFolder}\","
                    + $"\"output_folder\":\"{outputFolder}\","
                    + $"\"suffix\":\"{suffix}\","
                    + $"\"hand_du_target\":{handDUTarget.ToString("F3", CultureInfo.InvariantCulture)},"
                    + $"\"hand_io_target\":{handIOTarget.ToString("F3", CultureInfo.InvariantCulture)},"
                    + $"\"derived_count\":{derivedPaths.Count},"
                    + $"\"derived_paths\":[{string.Join(",", derivedPaths.Select(p => $"\"{p}\""))}]"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("DERIVE_WRIST_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private static void ApplyWristAdjustmentInMemory(
            AnimationClip clip,
            Animator animator,
            float handDUTarget, float handDUScale, float handDUMin, float handDUMax,
            float handIOTarget, float handIOScale, float handIOMin, float handIOMax,
            bool syncHandIK)
        {
            var bindings = AnimationUtility.GetCurveBindings(clip);
            EditorCurveBinding? bLDU = null, bRDU = null, bLIO = null, bRIO = null;
            var lHandQ = new Dictionary<string, EditorCurveBinding>();
            var rHandQ = new Dictionary<string, EditorCurveBinding>();
            var rootQ = new Dictionary<string, EditorCurveBinding>();

            foreach (var b in bindings)
            {
                if (b.propertyName == "Left Hand Down-Up") bLDU = b;
                else if (b.propertyName == "Right Hand Down-Up") bRDU = b;
                else if (b.propertyName == "Left Hand In-Out") bLIO = b;
                else if (b.propertyName == "Right Hand In-Out") bRIO = b;
                else if (b.propertyName.StartsWith("LeftHandQ.", StringComparison.Ordinal)) lHandQ[b.propertyName] = b;
                else if (b.propertyName.StartsWith("RightHandQ.", StringComparison.Ordinal)) rHandQ[b.propertyName] = b;
                else if (b.propertyName.StartsWith("RootQ.", StringComparison.Ordinal)) rootQ[b.propertyName] = b;
            }

            float[] sampleTimes = null;
            if (bLDU.HasValue)
            {
                var c = AnimationUtility.GetEditorCurve(clip, bLDU.Value);
                if (c != null && c.keys.Length > 0) sampleTimes = c.keys.Select(k => k.time).ToArray();
            }
            if (sampleTimes == null || sampleTimes.Length == 0)
            {
                int n = Mathf.Max(2, Mathf.RoundToInt(clip.length * clip.frameRate) + 1);
                sampleTimes = Enumerable.Range(0, n).Select(i => Mathf.Min(clip.length, i / clip.frameRate)).ToArray();
            }

            Quaternion[] origLWorld = null, origRWorld = null, origLGoal = null, origRGoal = null, bodyRots = null;
            Transform lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);

            if (syncHandIK && lHandQ.Count == 4 && rHandQ.Count == 4 && lHand != null && rHand != null)
            {
                origLWorld = new Quaternion[sampleTimes.Length];
                origRWorld = new Quaternion[sampleTimes.Length];
                origLGoal = new Quaternion[sampleTimes.Length];
                origRGoal = new Quaternion[sampleTimes.Length];
                bodyRots = new Quaternion[sampleTimes.Length];

                var cLQx = AnimationUtility.GetEditorCurve(clip, lHandQ["LeftHandQ.x"]);
                var cLQy = AnimationUtility.GetEditorCurve(clip, lHandQ["LeftHandQ.y"]);
                var cLQz = AnimationUtility.GetEditorCurve(clip, lHandQ["LeftHandQ.z"]);
                var cLQw = AnimationUtility.GetEditorCurve(clip, lHandQ["LeftHandQ.w"]);
                var cRQx = AnimationUtility.GetEditorCurve(clip, rHandQ["RightHandQ.x"]);
                var cRQy = AnimationUtility.GetEditorCurve(clip, rHandQ["RightHandQ.y"]);
                var cRQz = AnimationUtility.GetEditorCurve(clip, rHandQ["RightHandQ.z"]);
                var cRQw = AnimationUtility.GetEditorCurve(clip, rHandQ["RightHandQ.w"]);
                AnimationCurve cRootQx = rootQ.ContainsKey("RootQ.x") ? AnimationUtility.GetEditorCurve(clip, rootQ["RootQ.x"]) : null;
                AnimationCurve cRootQy = rootQ.ContainsKey("RootQ.y") ? AnimationUtility.GetEditorCurve(clip, rootQ["RootQ.y"]) : null;
                AnimationCurve cRootQz = rootQ.ContainsKey("RootQ.z") ? AnimationUtility.GetEditorCurve(clip, rootQ["RootQ.z"]) : null;
                AnimationCurve cRootQw = rootQ.ContainsKey("RootQ.w") ? AnimationUtility.GetEditorCurve(clip, rootQ["RootQ.w"]) : null;

                var origGraph = PlayableGraph.Create("CaptureOrigHand");
                origGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var origOut = AnimationPlayableOutput.Create(origGraph, "Anim", animator);
                var origPlay = AnimationClipPlayable.Create(origGraph, clip);
                origPlay.SetApplyFootIK(false);
                origPlay.SetApplyPlayableIK(false);
                origOut.SetSourcePlayable(origPlay);
                origGraph.Play();

                for (int i = 0; i < sampleTimes.Length; i++)
                {
                    float t = sampleTimes[i];
                    origPlay.SetTime(t); origGraph.Evaluate(0f);
                    origLWorld[i] = lHand.rotation;
                    origRWorld[i] = rHand.rotation;
                    origLGoal[i] = new Quaternion(cLQx.Evaluate(t), cLQy.Evaluate(t), cLQz.Evaluate(t), cLQw.Evaluate(t)).normalized;
                    origRGoal[i] = new Quaternion(cRQx.Evaluate(t), cRQy.Evaluate(t), cRQz.Evaluate(t), cRQw.Evaluate(t)).normalized;
                    bodyRots[i] = (cRootQx != null && cRootQy != null && cRootQz != null && cRootQw != null)
                        ? new Quaternion(cRootQx.Evaluate(t), cRootQy.Evaluate(t), cRootQz.Evaluate(t), cRootQw.Evaluate(t)).normalized
                        : Quaternion.identity;
                }
                origGraph.Destroy();
            }

            RemapCurveAroundMean(clip, bLDU, handDUTarget, handDUScale, handDUMin, handDUMax);
            RemapCurveAroundMean(clip, bRDU, handDUTarget, handDUScale, handDUMin, handDUMax);
            RemapCurveAroundMean(clip, bLIO, handIOTarget, handIOScale, handIOMin, handIOMax);
            RemapCurveAroundMean(clip, bRIO, handIOTarget, handIOScale, handIOMin, handIOMax);

            if (syncHandIK && origLWorld != null && lHand != null && rHand != null)
            {
                var kLQx = new Keyframe[sampleTimes.Length]; var kLQy = new Keyframe[sampleTimes.Length];
                var kLQz = new Keyframe[sampleTimes.Length]; var kLQw = new Keyframe[sampleTimes.Length];
                var kRQx = new Keyframe[sampleTimes.Length]; var kRQy = new Keyframe[sampleTimes.Length];
                var kRQz = new Keyframe[sampleTimes.Length]; var kRQw = new Keyframe[sampleTimes.Length];

                var newGraph = PlayableGraph.Create("CaptureNewHand");
                newGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var newOut = AnimationPlayableOutput.Create(newGraph, "Anim", animator);
                var newPlay = AnimationClipPlayable.Create(newGraph, clip);
                newPlay.SetApplyFootIK(false);
                newPlay.SetApplyPlayableIK(false);
                newOut.SetSourcePlayable(newPlay);
                newGraph.Play();

                Quaternion prevL = Quaternion.identity, prevR = Quaternion.identity;
                for (int i = 0; i < sampleTimes.Length; i++)
                {
                    float t = sampleTimes[i];
                    newPlay.SetTime(t); newGraph.Evaluate(0f);
                    Quaternion invBody = Quaternion.Inverse(bodyRots[i]);
                    Quaternion qL = ((invBody * (lHand.rotation * Quaternion.Inverse(origLWorld[i])) * bodyRots[i]) * origLGoal[i]).normalized;
                    Quaternion qR = ((invBody * (rHand.rotation * Quaternion.Inverse(origRWorld[i])) * bodyRots[i]) * origRGoal[i]).normalized;
                    if (i > 0 && Quaternion.Dot(prevL, qL) < 0f) qL = new Quaternion(-qL.x, -qL.y, -qL.z, -qL.w);
                    if (i > 0 && Quaternion.Dot(prevR, qR) < 0f) qR = new Quaternion(-qR.x, -qR.y, -qR.z, -qR.w);
                    prevL = qL; prevR = qR;
                    kLQx[i] = new Keyframe(t, qL.x); kLQy[i] = new Keyframe(t, qL.y);
                    kLQz[i] = new Keyframe(t, qL.z); kLQw[i] = new Keyframe(t, qL.w);
                    kRQx[i] = new Keyframe(t, qR.x); kRQy[i] = new Keyframe(t, qR.y);
                    kRQz[i] = new Keyframe(t, qR.z); kRQw[i] = new Keyframe(t, qR.w);
                }
                newGraph.Destroy();

                SetSmoothCurve(clip, lHandQ["LeftHandQ.x"], kLQx);
                SetSmoothCurve(clip, lHandQ["LeftHandQ.y"], kLQy);
                SetSmoothCurve(clip, lHandQ["LeftHandQ.z"], kLQz);
                SetSmoothCurve(clip, lHandQ["LeftHandQ.w"], kLQw);
                SetSmoothCurve(clip, rHandQ["RightHandQ.x"], kRQx);
                SetSmoothCurve(clip, rHandQ["RightHandQ.y"], kRQy);
                SetSmoothCurve(clip, rHandQ["RightHandQ.z"], kRQz);
                SetSmoothCurve(clip, rHandQ["RightHandQ.w"], kRQw);
            }
        }

        private static void ApplyAnkleAdjustmentInMemory(
            AnimationClip clip,
            Animator animator,
            float leftFootUD,
            float rightFootUD,
            float toesUD,
            bool syncFootIK)
        {
            ApplyRemappedAnkleAdjustment(clip, animator, leftFootUD, 0f, -2.0f, 2.0f, toesUD, syncFootIK);
        }

        private static void ApplyRemappedAnkleAdjustment(
            AnimationClip clip,
            Animator animator,
            float targetFootUD,
            float motionScale,
            float minClamp,
            float maxClamp,
            float toesUD,
            bool syncFootIK)
        {
            var bindings = AnimationUtility.GetCurveBindings(clip);
            EditorCurveBinding? bLeftFootUD = null;
            EditorCurveBinding? bRightFootUD = null;
            EditorCurveBinding? bLeftToesUD = null;
            EditorCurveBinding? bRightToesUD = null;
            var leftFootQBindings = new Dictionary<string, EditorCurveBinding>();
            var rightFootQBindings = new Dictionary<string, EditorCurveBinding>();
            var leftFootTBindings = new Dictionary<string, EditorCurveBinding>();
            var rightFootTBindings = new Dictionary<string, EditorCurveBinding>();
            var rootQBindings = new Dictionary<string, EditorCurveBinding>();

            foreach (var b in bindings)
            {
                if (b.propertyName == "Left Foot Up-Down") bLeftFootUD = b;
                else if (b.propertyName == "Right Foot Up-Down") bRightFootUD = b;
                else if (b.propertyName == "Left Toes Up-Down") bLeftToesUD = b;
                else if (b.propertyName == "Right Toes Up-Down") bRightToesUD = b;
                else if (b.propertyName.StartsWith("LeftFootQ.", StringComparison.Ordinal)) leftFootQBindings[b.propertyName] = b;
                else if (b.propertyName.StartsWith("RightFootQ.", StringComparison.Ordinal)) rightFootQBindings[b.propertyName] = b;
                else if (b.propertyName.StartsWith("LeftFootT.", StringComparison.Ordinal)) leftFootTBindings[b.propertyName] = b;
                else if (b.propertyName.StartsWith("RightFootT.", StringComparison.Ordinal)) rightFootTBindings[b.propertyName] = b;
                else if (b.propertyName.StartsWith("RootQ.", StringComparison.Ordinal)) rootQBindings[b.propertyName] = b;
            }

            // Capture original Foot rotations at every keyframe BEFORE editing (for exact delta FootIK sync)
            float[] sampleTimes = null;
            if (bLeftFootUD.HasValue)
            {
                var c = AnimationUtility.GetEditorCurve(clip, bLeftFootUD.Value);
                if (c != null && c.keys.Length > 0)
                    sampleTimes = c.keys.Select(k => k.time).ToArray();
            }
            if (sampleTimes == null || sampleTimes.Length == 0)
            {
                int n = Mathf.Max(2, Mathf.RoundToInt(clip.length * clip.frameRate) + 1);
                sampleTimes = Enumerable.Range(0, n).Select(i => Mathf.Min(clip.length, i / clip.frameRate)).ToArray();
            }

            Quaternion[] origLFootWorld = null, origRFootWorld = null;
            Quaternion[] origLGoalQ = null, origRGoalQ = null, bodyRotAtTime = null;
            Transform lFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);

            if (syncFootIK && leftFootQBindings.Count == 4 && rightFootQBindings.Count == 4 && lFoot != null && rFoot != null)
            {
                origLFootWorld = new Quaternion[sampleTimes.Length];
                origRFootWorld = new Quaternion[sampleTimes.Length];
                origLGoalQ = new Quaternion[sampleTimes.Length];
                origRGoalQ = new Quaternion[sampleTimes.Length];
                bodyRotAtTime = new Quaternion[sampleTimes.Length];

                var cLQx = AnimationUtility.GetEditorCurve(clip, leftFootQBindings["LeftFootQ.x"]);
                var cLQy = AnimationUtility.GetEditorCurve(clip, leftFootQBindings["LeftFootQ.y"]);
                var cLQz = AnimationUtility.GetEditorCurve(clip, leftFootQBindings["LeftFootQ.z"]);
                var cLQw = AnimationUtility.GetEditorCurve(clip, leftFootQBindings["LeftFootQ.w"]);
                var cRQx = AnimationUtility.GetEditorCurve(clip, rightFootQBindings["RightFootQ.x"]);
                var cRQy = AnimationUtility.GetEditorCurve(clip, rightFootQBindings["RightFootQ.y"]);
                var cRQz = AnimationUtility.GetEditorCurve(clip, rightFootQBindings["RightFootQ.z"]);
                var cRQw = AnimationUtility.GetEditorCurve(clip, rightFootQBindings["RightFootQ.w"]);

                AnimationCurve cRootQx = rootQBindings.ContainsKey("RootQ.x") ? AnimationUtility.GetEditorCurve(clip, rootQBindings["RootQ.x"]) : null;
                AnimationCurve cRootQy = rootQBindings.ContainsKey("RootQ.y") ? AnimationUtility.GetEditorCurve(clip, rootQBindings["RootQ.y"]) : null;
                AnimationCurve cRootQz = rootQBindings.ContainsKey("RootQ.z") ? AnimationUtility.GetEditorCurve(clip, rootQBindings["RootQ.z"]) : null;
                AnimationCurve cRootQw = rootQBindings.ContainsKey("RootQ.w") ? AnimationUtility.GetEditorCurve(clip, rootQBindings["RootQ.w"]) : null;

                var origGraph = PlayableGraph.Create("CaptureOrigFK");
                origGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var origOut = AnimationPlayableOutput.Create(origGraph, "Anim", animator);
                var origPlay = AnimationClipPlayable.Create(origGraph, clip);
                origPlay.SetApplyFootIK(false);
                origPlay.SetApplyPlayableIK(false);
                origOut.SetSourcePlayable(origPlay);
                origGraph.Play();

                for (int i = 0; i < sampleTimes.Length; i++)
                {
                    float t = sampleTimes[i];
                    origPlay.SetTime(t);
                    origGraph.Evaluate(0f);
                    origLFootWorld[i] = lFoot.rotation;
                    origRFootWorld[i] = rFoot.rotation;
                    origLGoalQ[i] = new Quaternion(cLQx.Evaluate(t), cLQy.Evaluate(t), cLQz.Evaluate(t), cLQw.Evaluate(t)).normalized;
                    origRGoalQ[i] = new Quaternion(cRQx.Evaluate(t), cRQy.Evaluate(t), cRQz.Evaluate(t), cRQw.Evaluate(t)).normalized;
                    bodyRotAtTime[i] = (cRootQx != null && cRootQy != null && cRootQz != null && cRootQw != null)
                        ? new Quaternion(cRootQx.Evaluate(t), cRootQy.Evaluate(t), cRootQz.Evaluate(t), cRootQw.Evaluate(t)).normalized
                        : Quaternion.identity;
                }
                origGraph.Destroy();
            }

            // Remap Left & Right Foot Up-Down muscle curves (preserving relative dynamics around mean)
            RemapCurveAroundMean(clip, bLeftFootUD, targetFootUD, motionScale, minClamp, maxClamp);
            RemapCurveAroundMean(clip, bRightFootUD, targetFootUD, motionScale, minClamp, maxClamp);

            // Optional Toes Up-Down adjustment
            if (Mathf.Abs(toesUD) > 1e-4f)
            {
                SetConstantCurve(clip, bLeftToesUD, toesUD);
                SetConstantCurve(clip, bRightToesUD, toesUD);
            }

            // Synchronize LeftFootQ & RightFootQ IK goal rotations by applying the exact local delta rotation
            // between original FK foot orientation and new FK foot orientation!
            if (syncFootIK && origLFootWorld != null && lFoot != null && rFoot != null)
            {
                var newLQx = new Keyframe[sampleTimes.Length];
                var newLQy = new Keyframe[sampleTimes.Length];
                var newLQz = new Keyframe[sampleTimes.Length];
                var newLQw = new Keyframe[sampleTimes.Length];
                var newRQx = new Keyframe[sampleTimes.Length];
                var newRQy = new Keyframe[sampleTimes.Length];
                var newRQz = new Keyframe[sampleTimes.Length];
                var newRQw = new Keyframe[sampleTimes.Length];
                var fkLFootPos = new Vector3[sampleTimes.Length];
                var fkRFootPos = new Vector3[sampleTimes.Length];

                var newGraph = PlayableGraph.Create("CaptureNewFK");
                newGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var newOut = AnimationPlayableOutput.Create(newGraph, "Anim", animator);
                var newPlay = AnimationClipPlayable.Create(newGraph, clip);
                newPlay.SetApplyFootIK(false);
                newPlay.SetApplyPlayableIK(false);
                newOut.SetSourcePlayable(newPlay);
                newGraph.Play();

                Quaternion prevLQ = Quaternion.identity;
                Quaternion prevRQ = Quaternion.identity;
                for (int i = 0; i < sampleTimes.Length; i++)
                {
                    float t = sampleTimes[i];
                    newPlay.SetTime(t);
                    newGraph.Evaluate(0f);
                    fkLFootPos[i] = lFoot.position;
                    fkRFootPos[i] = rFoot.position;

                    // Exact axis-independent world-space delta mapped into Root/body space and left-multiplied onto FootIK goal:
                    // newWorld = deltaWorld * origWorld => newGoalQ = (inv(bodyRot) * deltaWorld * bodyRot) * origGoalQ
                    Quaternion deltaWorldL = lFoot.rotation * Quaternion.Inverse(origLFootWorld[i]);
                    Quaternion deltaWorldR = rFoot.rotation * Quaternion.Inverse(origRFootWorld[i]);
                    Quaternion invBody = Quaternion.Inverse(bodyRotAtTime[i]);
                    Quaternion deltaBodyL = invBody * deltaWorldL * bodyRotAtTime[i];
                    Quaternion deltaBodyR = invBody * deltaWorldR * bodyRotAtTime[i];

                    Quaternion qL = (deltaBodyL * origLGoalQ[i]).normalized;
                    Quaternion qR = (deltaBodyR * origRGoalQ[i]).normalized;

                    // Keep quaternion hemisphere continuous across frames (no flip pop!)
                    if (i > 0 && Quaternion.Dot(prevLQ, qL) < 0f) qL = new Quaternion(-qL.x, -qL.y, -qL.z, -qL.w);
                    if (i > 0 && Quaternion.Dot(prevRQ, qR) < 0f) qR = new Quaternion(-qR.x, -qR.y, -qR.z, -qR.w);
                    prevLQ = qL;
                    prevRQ = qR;

                    newLQx[i] = new Keyframe(t, qL.x);
                    newLQy[i] = new Keyframe(t, qL.y);
                    newLQz[i] = new Keyframe(t, qL.z);
                    newLQw[i] = new Keyframe(t, qL.w);
                    newRQx[i] = new Keyframe(t, qR.x);
                    newRQy[i] = new Keyframe(t, qR.y);
                    newRQz[i] = new Keyframe(t, qR.z);
                    newRQw[i] = new Keyframe(t, qR.w);
                }
                newGraph.Destroy();

                SetSmoothCurve(clip, leftFootQBindings["LeftFootQ.x"], newLQx);
                SetSmoothCurve(clip, leftFootQBindings["LeftFootQ.y"], newLQy);
                SetSmoothCurve(clip, leftFootQBindings["LeftFootQ.z"], newLQz);
                SetSmoothCurve(clip, leftFootQBindings["LeftFootQ.w"], newLQw);
                SetSmoothCurve(clip, rightFootQBindings["RightFootQ.x"], newRQx);
                SetSmoothCurve(clip, rightFootQBindings["RightFootQ.y"], newRQy);
                SetSmoothCurve(clip, rightFootQBindings["RightFootQ.z"], newRQz);
                SetSmoothCurve(clip, rightFootQBindings["RightFootQ.w"], newRQw);

                // Closed-loop sync of LeftFootT / RightFootT so FootIK=true places Foot at the EXACT same
                // world position as FK (prevents sole-pivot swing from pushing toes below the floor!)
                if (leftFootTBindings.Count == 3 && rightFootTBindings.Count == 3)
                {
                    float hScale = Mathf.Max(0.1f, animator.humanScale);
                    for (int iter = 0; iter < 2; iter++)
                    {
                        var cLTx = AnimationUtility.GetEditorCurve(clip, leftFootTBindings["LeftFootT.x"]);
                        var cLTy = AnimationUtility.GetEditorCurve(clip, leftFootTBindings["LeftFootT.y"]);
                        var cLTz = AnimationUtility.GetEditorCurve(clip, leftFootTBindings["LeftFootT.z"]);
                        var cRTx = AnimationUtility.GetEditorCurve(clip, rightFootTBindings["RightFootT.x"]);
                        var cRTy = AnimationUtility.GetEditorCurve(clip, rightFootTBindings["RightFootT.y"]);
                        var cRTz = AnimationUtility.GetEditorCurve(clip, rightFootTBindings["RightFootT.z"]);

                        var kLTx = new Keyframe[sampleTimes.Length];
                        var kLTy = new Keyframe[sampleTimes.Length];
                        var kLTz = new Keyframe[sampleTimes.Length];
                        var kRTx = new Keyframe[sampleTimes.Length];
                        var kRTy = new Keyframe[sampleTimes.Length];
                        var kRTz = new Keyframe[sampleTimes.Length];

                        var ikGraph = PlayableGraph.Create("SyncFootT");
                        ikGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var ikOut = AnimationPlayableOutput.Create(ikGraph, "Anim", animator);
                        var ikPlay = AnimationClipPlayable.Create(ikGraph, clip);
                        ikPlay.SetApplyFootIK(true);
                        ikPlay.SetApplyPlayableIK(false);
                        ikOut.SetSourcePlayable(ikPlay);
                        ikGraph.Play();

                        for (int i = 0; i < sampleTimes.Length; i++)
                        {
                            float t = sampleTimes[i];
                            ikPlay.SetTime(t);
                            ikGraph.Evaluate(0f);

                            Quaternion invBody = Quaternion.Inverse(bodyRotAtTime[i]);
                            Vector3 errL = invBody * (fkLFootPos[i] - lFoot.position) / hScale;
                            Vector3 errR = invBody * (fkRFootPos[i] - rFoot.position) / hScale;

                            kLTx[i] = new Keyframe(t, cLTx.Evaluate(t) + errL.x);
                            kLTy[i] = new Keyframe(t, cLTy.Evaluate(t) + errL.y);
                            kLTz[i] = new Keyframe(t, cLTz.Evaluate(t) + errL.z);
                            kRTx[i] = new Keyframe(t, cRTx.Evaluate(t) + errR.x);
                            kRTy[i] = new Keyframe(t, cRTy.Evaluate(t) + errR.y);
                            kRTz[i] = new Keyframe(t, cRTz.Evaluate(t) + errR.z);
                        }
                        ikGraph.Destroy();

                        SetSmoothCurve(clip, leftFootTBindings["LeftFootT.x"], kLTx);
                        SetSmoothCurve(clip, leftFootTBindings["LeftFootT.y"], kLTy);
                        SetSmoothCurve(clip, leftFootTBindings["LeftFootT.z"], kLTz);
                        SetSmoothCurve(clip, rightFootTBindings["RightFootT.x"], kRTx);
                        SetSmoothCurve(clip, rightFootTBindings["RightFootT.y"], kRTy);
                        SetSmoothCurve(clip, rightFootTBindings["RightFootT.z"], kRTz);
                    }
                }
            }
        }

        private static void RemapCurveAroundMean(
            AnimationClip clip,
            EditorCurveBinding? bindingOpt,
            float targetMean,
            float motionScale,
            float minClamp,
            float maxClamp)
        {
            if (!bindingOpt.HasValue) return;
            var binding = bindingOpt.Value;
            var curve = AnimationUtility.GetEditorCurve(clip, binding);
            if (curve == null || curve.keys.Length == 0) return;

            var keys = curve.keys;
            float mean = 0f;
            for (int i = 0; i < keys.Length; i++) mean += keys[i].value;
            mean /= keys.Length;

            for (int i = 0; i < keys.Length; i++)
            {
                float remapped = targetMean + (keys[i].value - mean) * motionScale;
                keys[i].value = Mathf.Clamp(remapped, minClamp, maxClamp);
                keys[i].inTangent *= motionScale;
                keys[i].outTangent *= motionScale;
            }
            curve.keys = keys;
            AnimationUtility.SetEditorCurve(clip, binding, curve);
        }

        private static void SetConstantCurve(AnimationClip clip, EditorCurveBinding? bindingOpt, float value)
        {
            if (!bindingOpt.HasValue) return;
            var binding = bindingOpt.Value;
            var curve = AnimationUtility.GetEditorCurve(clip, binding);
            if (curve == null || curve.keys.Length == 0) return;
            var keys = curve.keys;
            for (int i = 0; i < keys.Length; i++)
            {
                keys[i].value = value;
                keys[i].inTangent = 0f;
                keys[i].outTangent = 0f;
            }
            curve.keys = keys;
            AnimationUtility.SetEditorCurve(clip, binding, curve);
        }

        private static void SetSmoothCurve(AnimationClip clip, EditorCurveBinding binding, Keyframe[] keys)
        {
            var curve = new AnimationCurve(keys);
            for (int i = 0; i < curve.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Auto);
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Auto);
            }
            AnimationUtility.SetEditorCurve(clip, binding, curve);
        }

        private static void MeasureFootGeometry(
            Animator animator,
            Transform lLower, Transform lFoot, Transform lToes,
            Transform rLower, Transform rFoot, Transform rToes,
            SkinnedMeshRenderer bodySmr,
            Mesh tmpBake,
            string tag)
        {
            float lAngle = ComputeAnkleAngleDeg(lLower, lFoot, lToes, out float lShinFloorDeg, out float lFootFloorDeg, out float lSagittalSign);
            float rAngle = ComputeAnkleAngleDeg(rLower, rFoot, rToes, out float rShinFloorDeg, out float rFootFloorDeg, out float rSagittalSign);

            float minMeshY = float.MaxValue;
            if (bodySmr != null && bodySmr.sharedMesh != null)
            {
                bodySmr.BakeMesh(tmpBake);
                var l2w = bodySmr.transform.localToWorldMatrix;
                foreach (var v in tmpBake.vertices)
                {
                    float wy = l2w.MultiplyPoint3x4(v).y;
                    if (wy < minMeshY) minMeshY = wy;
                }
            }

            Vector3 lKneeP = lLower != null ? lLower.position : Vector3.zero;
            Vector3 lFootP = lFoot != null ? lFoot.position : Vector3.zero;
            Vector3 lToesP = lToes != null ? lToes.position : Vector3.zero;
            Vector3 lFootFwd = (lToesP - lFootP).normalized;

            Debug.Log(
                $"ANKLE_DIAG[{tag}]: " +
                $"L_Ang={lAngle:F1}deg(true~{lAngle - 38.5f:F1}deg) " +
                $"Knee=({lKneeP.y:F3},{lKneeP.z:F3}) Foot=({lFootP.y:F3},{lFootP.z:F3}) Toes=({lToesP.y:F3},{lToesP.z:F3}) " +
                $"FootDirYZ=({lFootFwd.y:+0.00;-0.00},{lFootFwd.z:+0.00;-0.00}) | " +
                $"R_Ang={rAngle:F1}deg | MinMeshY={minMeshY:F4}m");
        }

        /// <summary>
        /// Computes interior shin-to-foot angle (standing neutral ~90 deg, straight pointed ~180 deg,
        /// hyper-extended past straight gives sagittalSign < 0 meaning bent BACKWARD past shin line!).
        /// Also returns elevation of shin (LowerLeg->Foot) and foot (Foot->Toes) relative to horizontal floor.
        /// </summary>
        private static float ComputeAnkleAngleDeg(
            Transform lowerLeg, Transform foot, Transform toes,
            out float shinElevDeg, out float footElevDeg, out float sagittalSign)
        {
            shinElevDeg = 0f;
            footElevDeg = 0f;
            sagittalSign = 1f;
            if (lowerLeg == null || foot == null || toes == null) return 0f;

            Vector3 shinUp = (lowerLeg.position - foot.position).normalized; // Foot -> Knee
            Vector3 shinDown = -shinUp; // Knee -> Foot
            Vector3 footFwd = (toes.position - foot.position).normalized;   // Foot -> Toes

            // Angle between Foot->Knee and Foot->Toes:
            //   Standing neutral = ~90 deg
            //   Pointed straight = 180 deg
            float interiorAngle = Vector3.Angle(shinUp, footFwd);

            // Elevation relative to floor (positive = pointing up, negative = pointing down, 0 = flat on floor)
            shinElevDeg = Mathf.Asin(Mathf.Clamp(shinDown.y, -1f, 1f)) * Mathf.Rad2Deg;
            footElevDeg = Mathf.Asin(Mathf.Clamp(footFwd.y, -1f, 1f)) * Mathf.Rad2Deg;

            // Signed sagittal check (in world YZ plane assuming character faces +Z):
            // Cross(shinUp, footFwd).x:
            //   Standing: shinUp=(0,+1,0), footFwd=(0,0,+1) => cross.x = +1 (anterior/front side = normal)
            //   Kneeling hyper-plantarflexed past 180 deg: foot bends UP behind shin => cross.x < 0!
            float crossX = Vector3.Cross(shinUp, footFwd).x;
            sagittalSign = crossX >= 0f ? 1f : -1f;
            return interiorAngle;
        }

        private static List<AnimationClip> LoadClipsSorted(string folder)
        {
            string[] guids = AssetDatabase.FindAssets("t:AnimationClip", new[] { folder });
            var clips = new List<AnimationClip>();
            foreach (string guid in guids)
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(p);
                if (c != null) clips.Add(c);
            }
            clips.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            return clips;
        }

        private static Animator GetSceneCharacterAnimator(out GameObject charGo)
        {
            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            charGo = null;
            if (harness != null)
            {
                harness.PrepareDeterministicDemo();
                harness.SelectVariant(0);
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                if (harness.variantInstances != null && harness.variantInstances.Length > 0)
                    charGo = harness.variantInstances[0];
            }
            var anim = charGo != null
                ? charGo.GetComponentInChildren<Animator>(true)
                : UnityEngine.Object.FindFirstObjectByType<Animator>();
            if (anim == null) throw new InvalidOperationException("No Animator found in scene.");
            if (charGo == null) charGo = anim.gameObject;
            return anim;
        }

        private static SkinnedMeshRenderer FindBodySkinnedMesh(GameObject charGo)
        {
            var smrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            foreach (var s in smrs)
            {
                if (string.Equals(s.name, "Milltina_body", StringComparison.OrdinalIgnoreCase)) return s;
            }
            SkinnedMeshRenderer best = null;
            int bestVerts = -1;
            foreach (var s in smrs)
            {
                if (s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 && s.sharedMesh != null && s.sharedMesh.vertexCount > bestVerts)
                {
                    best = s; bestVerts = s.sharedMesh.vertexCount;
                }
            }
            return best ?? (smrs.Length > 0 ? smrs[0] : null);
        }

        private static void EnsureAssetFolder(string assetFolderPath)
        {
            string[] parts = assetFolderPath.Replace('\\', '/').Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(cur, parts[i]);
                }
                cur = next;
            }
        }

        /// <summary>
        /// Quantitatively compares Kneel_003 vs Seiza_003 vertical amplitudes across all 3 Milltina variants:
        /// Chest world Y, RawClip palm Chest-Y & World-Y, final Shoulder/Elbow/BreastRoot/BreastTip/Socket Y,
        /// plus key shoulder/arm/elbow muscle curve ranges in both AnimationClips.
        /// </summary>
        public static void InspectKneelVsSeizaMotion3Batch()
        {
            try
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var kneelClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_003.anim");
                var seizaClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_003.anim");
                if (kneelClip == null || seizaClip == null)
                    throw new InvalidOperationException("Missing PZ1_Kneel_003.anim or PZ1_Seiza_003.anim.");

                string[] muscles = new[]
                {
                    "RootT.y", "Spine Front-Back", "Chest Front-Back",
                    "Left Shoulder Down-Up", "Left Arm Down-Up", "Left Arm Front-Back", "Left Forearm Stretch",
                    "Right Shoulder Down-Up", "Right Arm Down-Up", "Right Arm Front-Back", "Right Forearm Stretch"
                };
                foreach (string prop in muscles)
                {
                    var bk = AnimationUtility.GetCurveBindings(kneelClip).FirstOrDefault(b => b.propertyName == prop);
                    var bs = AnimationUtility.GetCurveBindings(seizaClip).FirstOrDefault(b => b.propertyName == prop);
                    float kMin = 0f, kMax = 0f, sMin = 0f, sMax = 0f;
                    if (!string.IsNullOrEmpty(bk.propertyName))
                    {
                        var c = AnimationUtility.GetEditorCurve(kneelClip, bk);
                        kMin = c.keys.Min(k => k.value); kMax = c.keys.Max(k => k.value);
                    }
                    if (!string.IsNullOrEmpty(bs.propertyName))
                    {
                        var c = AnimationUtility.GetEditorCurve(seizaClip, bs);
                        sMin = c.keys.Min(k => k.value); sMax = c.keys.Max(k => k.value);
                    }
                    Debug.Log($"M3_CURVE[{prop}]: Kneel=[{kMin:+0.000;-0.000}..{kMax:+0.000;-0.000}] (amp={(kMax - kMin):F3}) | Seiza=[{sMin:+0.000;-0.000}..{sMax:+0.000;-0.000}] (amp={(sMax - sMin):F3})");
                }

                Scene scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaMotionTest.unity", OpenSceneMode.Single);
                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                harness.PrepareDeterministicDemo();
                var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/GameCharacters/Common/Motions/CharacterMotionController.controller");

                float dt = 1f / 30f;
                int totalFrames = 120;
                for (int vIdx = 0; vIdx < harness.variantInstances.Length; vIdx++)
                {
                    harness.SelectVariant(vIdx);
                    var go = harness.variantInstances[vIdx];
                    var anim = go.GetComponentInChildren<Animator>(true);
                    var sb = go.GetComponentInChildren<SoftBodyBreastController>(true);
                    var rig = go.GetComponent<SelfHandBreastRigController>();
                    var gpz = go.GetComponent<GPZOpenXRContactBridge>();
                    var springs = go.GetComponentsInChildren<VRM.VRMSpringBone>(true);
                    foreach (var sp in springs) { sp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                    sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset(); sb.StepSoftBody(dt);
                    rig.CacheReferences(); rig.CalibrateSurfaceSockets(true);
                    gpz.CacheReferences(); gpz.CalibrateCleavageSockets(true);

                    Transform chest = anim.GetBoneTransform(HumanBodyBones.Chest);
                    Transform lSh = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                    Transform lEl = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                    Transform bTipL = sb.breastTipLeft != null ? sb.breastTipLeft : sb.breastLeft;
                    Transform bTipR = sb.breastTipRight != null ? sb.breastTipRight : sb.breastRight;

                    for (int posture = 0; posture < 2; posture++)
                    {
                        anim.runtimeAnimatorController = controller;
                        anim.applyRootMotion = false;
                        anim.Rebind();
                        anim.SetFloat("MotionSpeed", 1.0f);
                        anim.SetInteger("PostureMode", posture);
                        anim.SetInteger("MotionIndex", 2); // Motion 3
                        anim.Update(0f);
                        float stateLiftGain = MotionAnimatorIntegrationTool.GetRecommendedLiftFollowGain(posture, 2);
                        rig.ResetWeightsImmediate(1f, 1f, 0.70f, stateLiftGain, 1.0f, 0.011f);
                        rig.SetInteractionTargets(1f, 1f, 0.70f, stateLiftGain, 10f, 1.0f, 0.011f, CleavageSocketMode.Normal);
                        gpz.activeSocketMode = CleavageSocketMode.Normal;
                        sb.ResetSimulationState();
                        for (int w = 0; w < 20; w++)
                        {
                            anim.Update(dt); rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                        }

                        float chMin = 99f, chMax = -99f;
                        float rawPalmChMin = 99f, rawPalmChMax = -99f;
                        float rawPalmWMin = 99f, rawPalmWMax = -99f;
                        float bTipWMin = 99f, bTipWMax = -99f;
                        float bTipChMin = 99f, bTipChMax = -99f;
                        float sockYMin = 99f, sockYMax = -99f;
                        float shWMin = 99f, shWMax = -99f;
                        float elWMin = 99f, elWMax = -99f;
                        float bTopMin = 99f, bTopMax = -99f;
                        float bBotMin = 99f, bBotMax = -99f;
                        float kneeYMin = 99f, kneeYMax = -99f;
                        Transform lKnee = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);

                        // Collect breast vertices for exact baked cleavage top/bottom Y measurement!
                        SkinnedMeshRenderer bodySmrM3 = gpz.bodySkinnedMesh;
                        var bVertsM3 = new List<int>();
                        if (bodySmrM3 != null && bodySmrM3.sharedMesh != null)
                        {
                            var bSetM = new HashSet<int>();
                            var tLM = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                            var tRM = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                            for (int bi = 0; bi < bodySmrM3.bones.Length; bi++)
                                if (bodySmrM3.bones[bi] != null && (tLM.Contains(bodySmrM3.bones[bi]) || tRM.Contains(bodySmrM3.bones[bi]))) bSetM.Add(bi);
                            var bwsM = bodySmrM3.sharedMesh.boneWeights;
                            for (int vi = 0; vi < bwsM.Length; vi++)
                            {
                                var bw = bwsM[vi];
                                float wB = (bSetM.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bSetM.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                           (bSetM.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bSetM.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                if (wB >= 0.25f) bVertsM3.Add(vi);
                            }
                        }
                        var tmpM3Bake = new Mesh();

                        for (int f = 0; f < totalFrames; f++)
                        {
                            anim.Update(dt);
                            Vector3 rawPL = rig.GetLeftPalmWorldPosition();
                            float rpW = rawPL.y;
                            float rpC = chest.InverseTransformPoint(rawPL).y;
                            if (rpW < rawPalmWMin) rawPalmWMin = rpW; if (rpW > rawPalmWMax) rawPalmWMax = rpW;
                            if (rpC < rawPalmChMin) rawPalmChMin = rpC; if (rpC > rawPalmChMax) rawPalmChMax = rpC;

                            rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);

                            float chY = chest.position.y;
                            if (chY < chMin) chMin = chY; if (chY > chMax) chMax = chY;
                            Vector3 tipMid = 0.5f * (bTipL.position + bTipR.position);
                            float btW = tipMid.y;
                            float btC = chest.InverseTransformPoint(tipMid).y;
                            if (btW < bTipWMin) bTipWMin = btW; if (btW > bTipWMax) bTipWMax = btW;
                            if (btC < bTipChMin) bTipChMin = btC; if (btC > bTipChMax) bTipChMax = btC;
                            gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 sPos, out _);
                            if (sPos.y < sockYMin) sockYMin = sPos.y; if (sPos.y > sockYMax) sockYMax = sPos.y;
                            if (lSh != null) { if (lSh.position.y < shWMin) shWMin = lSh.position.y; if (lSh.position.y > shWMax) shWMax = lSh.position.y; }
                            if (lEl != null) { if (lEl.position.y < elWMin) elWMin = lEl.position.y; if (lEl.position.y > elWMax) elWMax = lEl.position.y; }
                            if (lKnee != null) { if (lKnee.position.y < kneeYMin) kneeYMin = lKnee.position.y; if (lKnee.position.y > kneeYMax) kneeYMax = lKnee.position.y; }

                            if (f % 3 == 0 && bodySmrM3 != null && bVertsM3.Count > 0)
                            {
                                bodySmrM3.forceMatrixRecalculationPerRender = true;
                                bodySmrM3.updateWhenOffscreen = true;
                                bodySmrM3.BakeMesh(tmpM3Bake);
                                var vvM = tmpM3Bake.vertices;
                                var l2wM = bodySmrM3.transform.localToWorldMatrix;
                                float fTop = -99f, fBot = 99f;
                                for (int bi = 0; bi < bVertsM3.Count; bi++)
                                {
                                    Vector3 wp = l2wM.MultiplyPoint3x4(vvM[bVertsM3[bi]]);
                                    if (Mathf.Abs(wp.x - sPos.x) < 0.045f)
                                    {
                                        if (wp.y > fTop) fTop = wp.y;
                                        if (wp.y < fBot) fBot = wp.y;
                                    }
                                }
                                if (fTop > -90f) { if (fTop < bTopMin) bTopMin = fTop; if (fTop > bTopMax) bTopMax = fTop; }
                                if (fBot < 90f)  { if (fBot < bBotMin) bBotMin = fBot; if (fBot > bBotMax) bBotMax = fBot; }
                            }
                        }
                        UnityEngine.Object.DestroyImmediate(tmpM3Bake);

                        float plugTopApproxY = sockYMin + 0.008f + 0.135f;
                        float tipRelCleavTopAtPeakUpCm = (plugTopApproxY - bTopMax) * 100f; // < 0 means tip HIDDEN below cleavage top at peak UP!
                        float tipRelCleavTopAtLowCm    = (plugTopApproxY - bTopMin) * 100f;
                        string pTag = posture == 0 ? "Kneel_003" : "Seiza_003";
                        Debug.Log(
                            $"M3_AMP[{go.name} {pTag}]: ChestY={(chMax - chMin) * 100f:F2}cm | " +
                            $"BreastTip(W={(bTipWMax - bTipWMin) * 100f:F2}cm, Ch={(bTipChMax - bTipChMin) * 100f:F2}cm) | " +
                            $"CleavBotY={(bBotMax - bBotMin) * 100f:F2}cm CleavTopY={(bTopMax - bTopMin) * 100f:F2}cm | " +
                            $"TipVsCleavTop(PeakUp={tipRelCleavTopAtPeakUpCm:+0.0;-0.0}cm, Low={tipRelCleavTopAtLowCm:+0.0;-0.0}cm) | " +
                            $"SocketY={(sockYMax - sockYMin) * 100f:F2}cm ElY={(elWMax - elWMin) * 100f:F2}cm KneeY={kneeYMin * 100f:F1}..{kneeYMax * 100f:F1}cm");
                    }
                }
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("M3_DIAG_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Idempotently enhances shoulder & elbow vertical pumping curves in PZ1_Seiza_003.anim using the unmodified
        /// PZ1_Kneel_003.anim arm rhythm as reference, so Seiza Motion 3 matches Kneel Motion 3 vertical breast/arm motion
        /// while keeping the seated Seiza pelvis locked on the heels.
        /// CLI args: -shoulderAmp (default 0.50), -shoulderBias (default 0.10), -armScale (default 1.55), -forearmScale (default 1.35)
        /// </summary>
        public static void EnhanceSeizaMotion3ShoulderElbowBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                float shoulderAmp  = float.Parse(GetArg(args, "-shoulderAmp",  "0.48"), CultureInfo.InvariantCulture);
                float shoulderBias = float.Parse(GetArg(args, "-shoulderBias", "0.10"), CultureInfo.InvariantCulture);
                float armScale     = float.Parse(GetArg(args, "-armScale",     "1.45"), CultureInfo.InvariantCulture);
                float forearmScale = float.Parse(GetArg(args, "-forearmScale", "1.30"), CultureInfo.InvariantCulture);
                float spineAcScale = float.Parse(GetArg(args, "-spineAcScale", "0.25"), CultureInfo.InvariantCulture);
                float chestAcScale = float.Parse(GetArg(args, "-chestAcScale", "0.25"), CultureInfo.InvariantCulture);
                float headAcScale  = float.Parse(GetArg(args, "-headAcScale",  "0.25"), CultureInfo.InvariantCulture);
                float neckAcScale  = float.Parse(GetArg(args, "-neckAcScale",  "0.25"), CultureInfo.InvariantCulture);
                float rootAcScale  = float.Parse(GetArg(args, "-rootAcScale",  "0.18"), CultureInfo.InvariantCulture);
                float rootLiftY    = float.Parse(GetArg(args, "-rootLiftY",    "0.020"), CultureInfo.InvariantCulture);

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                string kneelPath = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_003.anim";
                string seizaPath = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_003.anim";
                var kneelClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(kneelPath);
                var seizaClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(seizaPath);
                if (kneelClip == null || seizaClip == null)
                    throw new InvalidOperationException("Missing PZ1_Kneel_003.anim or PZ1_Seiza_003.anim.");

                Scene scene = EditorSceneManager.OpenScene(DefaultScenePath, OpenSceneMode.Single);
                var animator = GetSceneCharacterAnimator(out _);
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
                Transform lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);

                // Sample Kneel_003's clean unmodified palm-Y rhythm in Chest space to extract exact normalized phase u(t) in [-1, +1]
                var refCurve = AnimationUtility.GetEditorCurve(kneelClip,
                    AnimationUtility.GetCurveBindings(kneelClip).First(b => b.propertyName == "Left Arm Down-Up"));
                float[] times = refCurve.keys.Select(k => k.time).ToArray();
                float[] palmY = new float[times.Length];
                var g = PlayableGraph.Create("PhaseSample");
                g.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var o = AnimationPlayableOutput.Create(g, "Anim", animator);
                var p = AnimationClipPlayable.Create(g, kneelClip);
                p.SetApplyFootIK(false); p.SetApplyPlayableIK(false);
                o.SetSourcePlayable(p); g.Play();
                float sumY = 0f;
                for (int i = 0; i < times.Length; i++)
                {
                    p.SetTime(times[i]); g.Evaluate(0f);
                    float y = 0.5f * (chest.InverseTransformPoint(lHand.position).y + chest.InverseTransformPoint(rHand.position).y);
                    palmY[i] = y; sumY += y;
                }
                g.Destroy();

                float meanY = sumY / Mathf.Max(1, times.Length);
                float maxAbs = 1e-4f;
                for (int i = 0; i < times.Length; i++) maxAbs = Mathf.Max(maxAbs, Mathf.Abs(palmY[i] - meanY));

                // Save an unmodified in-memory copy of seizaClip for clean SyncHandIKFromFK delta reference
                var origSeizaCopy = UnityEngine.Object.Instantiate(seizaClip);

                // 1. Write smooth, UNCLIPPED in-phase Left/Right Shoulder Down-Up pumping curves onto Seiza_003
                var shKeys = new Keyframe[times.Length];
                for (int i = 0; i < times.Length; i++)
                {
                    float u = (palmY[i] - meanY) / maxAbs; // +1 at peak upward stroke, -1 at lowest stroke
                    float val = Mathf.Clamp(shoulderBias + shoulderAmp * u, -0.65f, 0.85f);
                    shKeys[i] = new Keyframe(times[i], val);
                }
                foreach (string prop in new[] { "Left Shoulder Down-Up", "Right Shoulder Down-Up" })
                {
                    var binding = AnimationUtility.GetCurveBindings(seizaClip).FirstOrDefault(b => b.propertyName == prop);
                    if (string.IsNullOrEmpty(binding.propertyName))
                        binding = EditorCurveBinding.FloatCurve("", typeof(Animator), prop);
                    SetSmoothCurve(seizaClip, binding, (Keyframe[])shKeys.Clone());
                }

                // 1b. Dampen forward-backward Root (Hips), Spine, Chest, Neck & Head rocking around the mean Seiza posture!
                void DampenSeizaAC(string prop, float acScale)
                {
                    var bs = AnimationUtility.GetCurveBindings(seizaClip).FirstOrDefault(b => b.propertyName == prop);
                    if (string.IsNullOrEmpty(bs.propertyName)) return;
                    var cs = AnimationUtility.GetEditorCurve(seizaClip, bs);
                    if (cs == null || cs.keys.Length < 2) return;
                    float avg = cs.keys.Average(k => k.value);
                    var ks = new Keyframe[cs.keys.Length];
                    for (int i = 0; i < cs.keys.Length; i++)
                        ks[i] = new Keyframe(cs.keys[i].time, avg + (cs.keys[i].value - avg) * acScale);
                    SetSmoothCurve(seizaClip, bs, ks);
                }
                DampenSeizaAC("RootT.z", rootAcScale);
                // Slerp RootQ cleanly toward its mean quaternion (normalized!) so hips pitch rocking shrinks without distortion
                var bQx = AnimationUtility.GetCurveBindings(seizaClip).FirstOrDefault(b => b.propertyName == "RootQ.x");
                var bQy = AnimationUtility.GetCurveBindings(seizaClip).FirstOrDefault(b => b.propertyName == "RootQ.y");
                var bQz = AnimationUtility.GetCurveBindings(seizaClip).FirstOrDefault(b => b.propertyName == "RootQ.z");
                var bQw = AnimationUtility.GetCurveBindings(seizaClip).FirstOrDefault(b => b.propertyName == "RootQ.w");
                if (!string.IsNullOrEmpty(bQx.propertyName) && !string.IsNullOrEmpty(bQw.propertyName))
                {
                    var cQx = AnimationUtility.GetEditorCurve(seizaClip, bQx);
                    var cQy = AnimationUtility.GetEditorCurve(seizaClip, bQy);
                    var cQz = AnimationUtility.GetEditorCurve(seizaClip, bQz);
                    var cQw = AnimationUtility.GetEditorCurve(seizaClip, bQw);
                    int nq = cQx.keys.Length;
                    Vector4 qSum = Vector4.zero;
                    var qArr = new Quaternion[nq];
                    for (int i = 0; i < nq; i++)
                    {
                        float t = cQx.keys[i].time;
                        Quaternion q = new Quaternion(cQx.Evaluate(t), cQy.Evaluate(t), cQz.Evaluate(t), cQw.Evaluate(t)).normalized;
                        if (i > 0 && Quaternion.Dot(qArr[0], q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                        qArr[i] = q;
                        qSum += new Vector4(q.x, q.y, q.z, q.w);
                    }
                    Quaternion qMean = new Quaternion(qSum.x, qSum.y, qSum.z, qSum.w).normalized;
                    var kQx = new Keyframe[nq]; var kQy = new Keyframe[nq]; var kQz = new Keyframe[nq]; var kQw = new Keyframe[nq];
                    for (int i = 0; i < nq; i++)
                    {
                        float t = cQx.keys[i].time;
                        Quaternion qNew = Quaternion.Slerp(qMean, qArr[i], rootAcScale);
                        kQx[i] = new Keyframe(t, qNew.x); kQy[i] = new Keyframe(t, qNew.y);
                        kQz[i] = new Keyframe(t, qNew.z); kQw[i] = new Keyframe(t, qNew.w);
                    }
                    SetSmoothCurve(seizaClip, bQx, kQx); SetSmoothCurve(seizaClip, bQy, kQy);
                    SetSmoothCurve(seizaClip, bQz, kQz); SetSmoothCurve(seizaClip, bQw, kQw);
                }
                DampenSeizaAC("Spine Front-Back", spineAcScale);
                DampenSeizaAC("Chest Front-Back", chestAcScale);
                DampenSeizaAC("Head Nod Down-Up", headAcScale);
                DampenSeizaAC("Neck Nod Down-Up", neckAcScale);

                // 1c. Subtle strictly-vertical seated hip lift (0 .. +rootLiftY, NEVER below resting heel height!)
                //     in-phase with the hand up-stroke, with matching tiny hip/knee opening so knees stay planted on floor!
                //     Restores Kneel_003's upper-cleavage vertical lift (hiding plug tip completely at peak UP) with ZERO Z head bob!
                if (rootLiftY > 1e-4f)
                {
                    var bRy = AnimationUtility.GetCurveBindings(seizaClip).FirstOrDefault(b => b.propertyName == "RootT.y");
                    if (!string.IsNullOrEmpty(bRy.propertyName))
                    {
                        var cRy = AnimationUtility.GetEditorCurve(seizaClip, bRy);
                        float baseRy = cRy.keys.Average(k => k.value);
                        var kRy = new Keyframe[times.Length];
                        for (int i = 0; i < times.Length; i++)
                        {
                            float u01 = 0.5f * ((palmY[i] - meanY) / maxAbs + 1f); // 0 at lowest stroke, 1 at highest stroke
                            kRy[i] = new Keyframe(times[i], baseRy + rootLiftY * u01);
                        }
                        SetSmoothCurve(seizaClip, bRy, kRy);
                    }
                    // Open thighs/knees gently by ~3-4 deg on up-stroke so knees stay planted on the floor as hips rise +rootLiftY!
                    float hipOpen = rootLiftY * 3.2f; // ~0.058 muscle units for 1.8cm lift
                    float kneeOpen = rootLiftY * 4.5f; // ~0.081 muscle units for 1.8cm lift
                    void ModLegCurve(string prop, float deltaAtTop, float minC, float maxC)
                    {
                        var bl = AnimationUtility.GetCurveBindings(seizaClip).FirstOrDefault(b => b.propertyName == prop);
                        if (string.IsNullOrEmpty(bl.propertyName)) return;
                        var cl = AnimationUtility.GetEditorCurve(seizaClip, bl);
                        var kl = new Keyframe[times.Length];
                        for (int i = 0; i < times.Length; i++)
                        {
                            float u01 = 0.5f * ((palmY[i] - meanY) / maxAbs + 1f);
                            kl[i] = new Keyframe(times[i], Mathf.Clamp(cl.Evaluate(times[i]) + deltaAtTop * u01, minC, maxC));
                        }
                        SetSmoothCurve(seizaClip, bl, kl);
                    }
                    ModLegCurve("Left Upper Leg Front-Back",  -hipOpen,  -0.98f, 0.50f);
                    ModLegCurve("Right Upper Leg Front-Back", -hipOpen,  -0.98f, 0.50f);
                    ModLegCurve("Left Lower Leg Stretch",     +kneeOpen, -0.98f, -0.35f);
                    ModLegCurve("Right Lower Leg Stretch",    +kneeOpen, -0.98f, -0.35f);
                }

                // 2. Idempotently scale Arm Down-Up & Forearm Stretch AC amplitude around mean from Kneel_003's original curves
                void ScaleFromKneel(string prop, float scale, float minClamp, float maxClamp)
                {
                    var bk = AnimationUtility.GetCurveBindings(kneelClip).FirstOrDefault(b => b.propertyName == prop);
                    var bs = AnimationUtility.GetCurveBindings(seizaClip).FirstOrDefault(b => b.propertyName == prop);
                    if (string.IsNullOrEmpty(bk.propertyName) || string.IsNullOrEmpty(bs.propertyName)) return;
                    var ck = AnimationUtility.GetEditorCurve(kneelClip, bk);
                    float avg = ck.keys.Average(k => k.value);
                    var ks = new Keyframe[ck.keys.Length];
                    for (int i = 0; i < ck.keys.Length; i++)
                    {
                        float v = Mathf.Clamp(avg + (ck.keys[i].value - avg) * scale, minClamp, maxClamp);
                        ks[i] = new Keyframe(ck.keys[i].time, v);
                    }
                    SetSmoothCurve(seizaClip, bs, ks);
                }

                ScaleFromKneel("Left Arm Down-Up",     armScale,     -0.95f, 0.95f);
                ScaleFromKneel("Right Arm Down-Up",    armScale,     -0.95f, 0.95f);
                ScaleFromKneel("Left Forearm Stretch",  forearmScale, -0.95f, 0.95f);
                ScaleFromKneel("Right Forearm Stretch", forearmScale, -0.95f, 0.95f);

                // 3. Synchronize Hand IK goals cleanly from updated FK shoulder+arm+forearm curves
                SyncHandIKFromFK(origSeizaCopy, seizaClip, animator);
                UnityEngine.Object.DestroyImmediate(origSeizaCopy);

                EditorUtility.SetDirty(seizaClip);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                Debug.Log($"SEIZA_M3_ENHANCED: clip={seizaPath} shoulderAmp={shoulderAmp:F2} shoulderBias={shoulderBias:F2} armScale={armScale:F2} forearmScale={forearmScale:F2}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("SEIZA_M3_ENHANCE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Frame-by-frame diagnostic of Seiza_003 (Cow100) to pinpoint:
        ///   1) Exact frames & causes of arm/elbow/hand jerk (acceleration spikes) at top turnaround & loop seam
        ///   2) Exact Head world Z travel & Spine/Chest/Neck/Head Front-Back muscle curves
        /// </summary>
        public static void InspectSeizaMotion3JerkAndHeadBatch()
        {
            try
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var kneelClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_003.anim");
                var seizaClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_003.anim");
                Debug.Log($"M3_CLIP_INFO: KneelLen={kneelClip.length:F4}s SeizaLen={seizaClip.length:F4}s SeizaFPS={seizaClip.frameRate:F1} Loop={seizaClip.isLooping}");

                string[] headMuscles = new[]
                {
                    "RootT.z", "RootQ.x",
                    "Spine Front-Back", "Chest Front-Back", "UpperChest Front-Back",
                    "Neck Nod Down-Up", "Head Nod Down-Up",
                    "Left Shoulder Down-Up", "Left Arm Down-Up", "Left Forearm Stretch"
                };
                foreach (string prop in headMuscles)
                {
                    var bs = AnimationUtility.GetCurveBindings(seizaClip).FirstOrDefault(b => b.propertyName == prop);
                    var bk = AnimationUtility.GetCurveBindings(kneelClip).FirstOrDefault(b => b.propertyName == prop);
                    if (!string.IsNullOrEmpty(bs.propertyName))
                    {
                        var cs = AnimationUtility.GetEditorCurve(seizaClip, bs);
                        float sMin = cs.keys.Min(k => k.value), sMax = cs.keys.Max(k => k.value);
                        float seamDiff = Mathf.Abs(cs.keys[0].value - cs.keys[cs.keys.Length - 1].value);
                        float kAmp = 0f;
                        if (!string.IsNullOrEmpty(bk.propertyName))
                        {
                            var ck = AnimationUtility.GetEditorCurve(kneelClip, bk);
                            kAmp = ck.keys.Max(k => k.value) - ck.keys.Min(k => k.value);
                        }
                        Debug.Log($"M3_HEAD_CURVE[{prop}]: keys={cs.keys.Length} Seiza=[{sMin:+0.000;-0.000}..{sMax:+0.000;-0.000}] (amp={(sMax - sMin):F3}, seam={seamDiff:F4}) | KneelAmp={kAmp:F3}");
                    }
                }

                Scene scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaMotionTest.unity", OpenSceneMode.Single);
                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                harness.PrepareDeterministicDemo();
                harness.SelectVariant(0); // Cow100
                var go = harness.variantInstances[0];
                var anim = go.GetComponentInChildren<Animator>(true);
                var sb = go.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = go.GetComponent<SelfHandBreastRigController>();
                var gpz = go.GetComponent<GPZOpenXRContactBridge>();
                var springs = go.GetComponentsInChildren<VRM.VRMSpringBone>(true);
                var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/GameCharacters/Common/Motions/CharacterMotionController.controller");

                float dt = 1f / 30f;
                foreach (var sp in springs) { sp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset(); sb.StepSoftBody(dt);
                rig.CacheReferences(); rig.CalibrateSurfaceSockets(true);
                gpz.CacheReferences(); gpz.CalibrateCleavageSockets(true);

                Transform chest = anim.GetBoneTransform(HumanBodyBones.Chest);
                Transform head  = anim.GetBoneTransform(HumanBodyBones.Head);
                Transform lEl   = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform bTipL = sb.breastTipLeft != null ? sb.breastTipLeft : sb.breastLeft;

                for (int posture = 0; posture < 2; posture++)
                {
                    anim.runtimeAnimatorController = controller;
                    anim.applyRootMotion = false;
                    anim.Rebind();
                    anim.SetFloat("MotionSpeed", 1.0f);
                    anim.SetInteger("PostureMode", posture);
                    anim.SetInteger("MotionIndex", 2);
                    anim.Update(0f);
                    float lg = MotionAnimatorIntegrationTool.GetRecommendedLiftFollowGain(posture, 2);
                    rig.ResetWeightsImmediate(1f, 1f, 0.70f, lg, 1.0f, 0.011f);
                    rig.SetInteractionTargets(1f, 1f, 0.70f, lg, 10f, 1.0f, 0.011f, CleavageSocketMode.Normal);
                    gpz.activeSocketMode = CleavageSocketMode.Normal;
                    sb.ResetSimulationState();
                    for (int w = 0; w < 30; w++)
                    {
                        anim.Update(dt); rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                    }

                    int N = 60;
                    var rawPalmY = new float[N];
                    var tipY = new float[N];
                    var elPos = new Vector3[N];
                    var hdPos = new Vector3[N];
                    var headPos = new Vector3[N];
                    var hipsZArr = new float[N];
                    var chestZArr = new float[N];
                    var chestPitchArr = new float[N];
                    var breastAngArr = new float[N];
                    float headZMin = 99f, headZMax = -99f, headYMin = 99f, headYMax = -99f;
                    float chestZMin = 99f, chestZMax = -99f;
                    Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                    Quaternion restBLRot = sb.breastLeft.localRotation;

                    for (int f = 0; f < N; f++)
                    {
                        anim.Update(dt);
                        rawPalmY[f] = chest.InverseTransformPoint(rig.GetLeftPalmWorldPosition()).y;
                        rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                        tipY[f] = bTipL.position.y;
                        elPos[f] = lEl.position;
                        hdPos[f] = lHand.position;
                        headPos[f] = head.position;
                        hipsZArr[f] = hips != null ? hips.position.z : 0f;
                        chestZArr[f] = chest.position.z;
                        chestPitchArr[f] = Mathf.Asin(Mathf.Clamp(chest.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                        breastAngArr[f] = Quaternion.Angle(restBLRot, sb.breastLeft.localRotation);
                        if (head.position.z < headZMin) headZMin = head.position.z;
                        if (head.position.z > headZMax) headZMax = head.position.z;
                        if (head.position.y < headYMin) headYMin = head.position.y;
                        if (head.position.y > headYMax) headYMax = head.position.y;
                        if (chest.position.z < chestZMin) chestZMin = chest.position.z;
                        if (chest.position.z > chestZMax) chestZMax = chest.position.z;
                    }

                    float maxElAcc = 0f, maxHdAcc = 0f, maxTipAcc = 0f;
                    int worstElF = 0, worstHdF = 0;
                    for (int f = 1; f < N - 1; f++)
                    {
                        float elA = (elPos[f + 1] - 2f * elPos[f] + elPos[f - 1]).magnitude * 1000f; // mm/frame^2
                        float hdA = (hdPos[f + 1] - 2f * hdPos[f] + hdPos[f - 1]).magnitude * 1000f;
                        float tpA = Mathf.Abs(tipY[f + 1] - 2f * tipY[f] + tipY[f - 1]) * 1000f;
                        if (elA > maxElAcc) { maxElAcc = elA; worstElF = f; }
                        if (hdA > maxHdAcc) { maxHdAcc = hdA; worstHdF = f; }
                        if (tpA > maxTipAcc) maxTipAcc = tpA;
                    }
                    string pName = posture == 0 ? "Kneel_003" : "Seiza_003";
                    Debug.Log(
                        $"M3_SMOOTH[{pName}]: HeadZ={(headZMax - headZMin) * 100f:F2}cm HeadY={(headYMax - headYMin) * 100f:F2}cm ChestZ={(chestZMax - chestZMin) * 100f:F2}cm " +
                        $"HipsZ={(hipsZArr.Max() - hipsZArr.Min()) * 100f:F2}cm ChestPitch={(chestPitchArr.Max() - chestPitchArr.Min()):F1}deg | " +
                        $"MaxAcc(El={maxElAcc:F2}mm@f{worstElF}, Hand={maxHdAcc:F2}mm@f{worstHdF}, TipY={maxTipAcc:F2}mm)");

                    if (posture == 1)
                    {
                        for (int f = 43; f <= 58; f++)
                        {
                            float elA = (elPos[f + 1] - 2f * elPos[f] + elPos[f - 1]).magnitude * 1000f;
                            float hdA = (hdPos[f + 1] - 2f * hdPos[f] + hdPos[f - 1]).magnitude * 1000f;
                            float tpV = (tipY[f] - tipY[f - 1]) * 1000f;
                            Debug.Log($"M3_TRACE[f={f:D2}]: RawPalmChY={rawPalmY[f]*100f:+0.00;-0.00}cm TipY={tipY[f]*100f:F2}cm(d={tpV:+0.0;-0.0}mm) BAng={breastAngArr[f]:F1}deg ElAcc={elA:F1} HdAcc={hdA:F1} | HipsZ={hipsZArr[f]*100f:F1} ChZ={chestZArr[f]*100f:F1} ChP={chestPitchArr[f]:+0.0;-0.0}deg HdZ={headPos[f].z*100f:F1}");
                        }
                    }
                }
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("M3_JERK_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Reusable batchmode entry point: extracts upper-body motion (shoulders, arms, forearms, hands, fingers,
        /// and damped torso rhythm) from imported VMD Humanoid clips, combines them onto fixed lower-body Kneel / Seiza
        /// poses derived from approved reference clips (Hips-Lock + Auto-Flat-Shin + Knee-Lock + FootIK sync),
        /// and runs full 3-variant closed-loop breast/hand/thumb/GPZ-Normal-socket diagnostics!
        /// </summary>
        public static void DeriveVmdUpperOnFixedLowerBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string kneelVmdPath  = GetArg(args, "-kneelVmdClip", "Assets/GameCharacters/Common/Motions/VMD_Alt/VMD_Alt_003.anim");
                string seizaVmdPath  = GetArg(args, "-seizaVmdClip", "Assets/GameCharacters/Common/Motions/VMD_Alt/VMD_Alt_001.anim");
                string kneelRefPath  = GetArg(args, "-kneelRefClip", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_003.anim");
                string seizaRefPath  = GetArg(args, "-seizaRefClip", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_001.anim");
                string outputFolder  = GetArg(args, "-outputFolder", "Assets/GameCharacters/Common/Motions/VMD_Alt_Derived");
                string scenePath     = GetArg(args, "-motionScene", "Assets/Scenes/MilltinaMotionTest.unity");
                float kneelArmGain   = float.Parse(GetArg(args, "-kneelArmGain", "1.05"), CultureInfo.InvariantCulture);
                float seizaArmGain   = float.Parse(GetArg(args, "-seizaArmGain", "1.05"), CultureInfo.InvariantCulture);
                float kneelLiftGain  = float.Parse(GetArg(args, "-kneelLiftGain", "1.95"), CultureInfo.InvariantCulture);
                float seizaLiftGain  = float.Parse(GetArg(args, "-seizaLiftGain", "2.20"), CultureInfo.InvariantCulture);
                float underLiftM     = float.Parse(GetArg(args, "-underLiftMeters", "0.018"), CultureInfo.InvariantCulture);
                float kneelShPump    = float.Parse(GetArg(args, "-kneelShPump", "0.24"), CultureInfo.InvariantCulture);
                float seizaShPump    = float.Parse(GetArg(args, "-seizaShPump", "0.36"), CultureInfo.InvariantCulture);
                float kneelArmPump   = float.Parse(GetArg(args, "-kneelArmPump", "0.07"), CultureInfo.InvariantCulture);
                float seizaArmPump   = float.Parse(GetArg(args, "-seizaArmPump", "0.11"), CultureInfo.InvariantCulture);
                float chestRollAmp   = float.Parse(GetArg(args, "-chestRollAmp", "0.13"), CultureInfo.InvariantCulture);
                bool skipSeiza       = args.Contains("-skipSeiza");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                EnsureAssetFolder(outputFolder);

                var kneelVmdClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(kneelVmdPath);
                var seizaVmdClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(seizaVmdPath);
                var kneelRefClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(kneelRefPath);
                var seizaRefClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(seizaRefPath);
                if (kneelVmdClip == null || seizaVmdClip == null || kneelRefClip == null || seizaRefClip == null)
                    throw new FileNotFoundException($"Missing clip(s): kneelVmd={kneelVmdClip!=null}, seizaVmd={seizaVmdClip!=null}, kneelRef={kneelRefClip!=null}, seizaRef={seizaRefClip!=null}");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                    throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (harness == null) throw new InvalidOperationException("No SoftBodyTestHarness found in motion scene.");
                harness.PrepareDeterministicDemo();
                harness.SelectVariant(0);
                GameObject cowGo = harness.variantInstances[0];
                var cowAnim = cowGo.GetComponentInChildren<Animator>(true);
                var cowBodySmr = FindBodySkinnedMesh(cowGo);
                cowAnim.enabled = true;
                cowAnim.applyRootMotion = false;
                cowAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                // 1. Build Kneel (alt③) with upright FIXED lower body + slight upper-body arch back + upward-looking face
                //    + in-phase alternating upward shoulder/arm pump so peak breast top hides the 13.5cm plug tip!
                string outKneelPath = $"{outputFolder.TrimEnd('/')}/VMD_Kneel_Alt03.anim";
                var outKneelClip = BuildVmdUpperFixedLowerClip(
                    cowAnim, cowBodySmr,
                    kneelVmdClip, kneelRefClip,
                    "VMD_Kneel_Alt03", outKneelPath,
                    startFrame: 20, endFrame: 59, fps: 30,
                    armStrokeGain: kneelArmGain,
                    torsoRhythmScale: 0.0f,
                    overrideSpineFB: 0.00f,
                    overrideChestFB: 0.258f,
                    overrideNeckNod: 0.10f,
                    overrideHeadNod: 0.22f,
                    levelShinToFloor: true,
                    overrideHipsPitchDeg: 8.0f,
                    upwardShoulderPump: kneelShPump,
                    upwardArmPump: kneelArmPump,
                    chestRollPump: chestRollAmp);

                // 2. Build Seiza (alt①) with FIXED lower body + in-phase alternating upward shoulder/arm/chest pump!
                string outSeizaPath = $"{outputFolder.TrimEnd('/')}/VMD_Seiza_Alt01.anim";
                AnimationClip outSeizaClip;
                if (skipSeiza && AssetDatabase.LoadAssetAtPath<AnimationClip>(outSeizaPath) != null)
                {
                    outSeizaClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(outSeizaPath);
                }
                else
                {
                    outSeizaClip = BuildVmdUpperFixedLowerClip(
                        cowAnim, cowBodySmr,
                        seizaVmdClip, seizaRefClip,
                        "VMD_Seiza_Alt01", outSeizaPath,
                        startFrame: 24, endFrame: 70, fps: 30,
                        armStrokeGain: seizaArmGain,
                        torsoRhythmScale: 0.25f,
                        overrideSpineFB: -0.350f,
                        overrideChestFB: 0.165f,
                        overrideNeckNod: -0.047f,
                        overrideHeadNod: -0.240f,
                        levelShinToFloor: true,
                        overrideHipsPitchDeg: float.NaN,
                        upwardShoulderPump: seizaShPump,
                        upwardArmPump: seizaArmPump,
                        chestRollPump: chestRollAmp);
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                // 3. Run full 3-variant closed-loop breast/hand/thumb/GPZ-Normal-socket + TipVsCleavTop & Strain diagnostics!
                var diagSummaries = new List<string>();
                var specs = new[]
                {
                    (clip: outKneelClip, label: "Kneel_Alt03", isSeiza: false, liftGain: kneelLiftGain),
                    (clip: outSeizaClip, label: "Seiza_Alt01", isSeiza: true,  liftGain: seizaLiftGain)
                };

                for (int vi = 0; vi < harness.variantInstances.Length; vi++)
                {
                    harness.SelectVariant(vi);
                    GameObject vGo = harness.variantInstances[vi];
                    if (vGo == null) continue;
                    foreach (var sp in specs)
                    {
                        string s = RunVmdDerivedFullInteractionDiagnostic(vGo, sp.clip, sp.label, sp.isSeiza, sp.liftGain, underLiftM);
                        diagSummaries.Add(s);
                    }
                }

                string json = "{"
                    + $"\"output_folder\":\"{outputFolder}\","
                    + $"\"kneel_clip\":\"{outKneelPath}\","
                    + $"\"seiza_clip\":\"{outSeizaPath}\","
                    + $"\"kneel_lift_gain\":{kneelLiftGain.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"seiza_lift_gain\":{seizaLiftGain.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"diagnostics\":[{string.Join(",", diagSummaries)}]"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("VMD_DERIVE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private static AnimationClip BuildVmdUpperFixedLowerClip(
            Animator animator,
            SkinnedMeshRenderer bodySmr,
            AnimationClip vmdClip,
            AnimationClip refLowerClip,
            string newName,
            string outAssetPath,
            int startFrame,
            int endFrame,
            int fps,
            float armStrokeGain,
            float torsoRhythmScale,
            float overrideSpineFB,
            float overrideChestFB,
            float overrideNeckNod,
            float overrideHeadNod,
            bool levelShinToFloor,
            float overrideHipsPitchDeg = float.NaN,
            float upwardShoulderPump = 0f,
            float upwardArmPump = 0f,
            float chestRollPump = 0f)
        {
            int numFrames = Mathf.Max(2, endFrame - startFrame);
            float dt = 1f / fps;
            float[] sampleTimes = new float[numFrames + 1];
            for (int i = 0; i <= numFrames; i++) sampleTimes[i] = i * dt;

            // Collect reference curves and compute their time-averaged static lower-body values
            var refBindings = AnimationUtility.GetCurveBindings(refLowerClip);
            var refCurveMap = new Dictionary<string, AnimationCurve>();
            var refMeans = new Dictionary<string, float>();
            foreach (var b in refBindings)
            {
                if (b.type != typeof(Animator) || !string.IsNullOrEmpty(b.path)) continue;
                var c = AnimationUtility.GetEditorCurve(refLowerClip, b);
                if (c == null) continue;
                refCurveMap[b.propertyName] = c;
                float sum = 0f;
                int sc = 16;
                for (int k = 0; k < sc; k++) sum += c.Evaluate((float)k / sc * Mathf.Max(0.05f, refLowerClip.length));
                refMeans[b.propertyName] = sum / sc;
            }

            // Collect VMD upper-body curves
            var vmdBindings = AnimationUtility.GetCurveBindings(vmdClip);
            var vmdCurveMap = new Dictionary<string, AnimationCurve>();
            foreach (var b in vmdBindings)
            {
                if (b.type != typeof(Animator) || !string.IsNullOrEmpty(b.path)) continue;
                var c = AnimationUtility.GetEditorCurve(vmdClip, b);
                if (c != null) vmdCurveMap[b.propertyName] = c;
            }

            // Measure reference clip's average Hips pitch and t=0 FootIK baseline for exact FootIK synchronization
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform lLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform rLower = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            Transform lFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);

            Quaternion origLFootWorld = Quaternion.identity, origRFootWorld = Quaternion.identity;
            Quaternion origBodyRot = Quaternion.identity;
            Quaternion origLGoalQ = Quaternion.identity, origRGoalQ = Quaternion.identity;
            float avgHipsPitchDeg = 0f;
            {
                var gR = PlayableGraph.Create("RefSample"); gR.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var oR = AnimationPlayableOutput.Create(gR, "Anim", animator);
                var pR = AnimationClipPlayable.Create(gR, refLowerClip); pR.SetApplyFootIK(false); pR.SetApplyPlayableIK(false);
                oR.SetSourcePlayable(pR); gR.Play();

                pR.SetTime(0.0); gR.Evaluate(0f);
                if (lFoot != null) origLFootWorld = lFoot.rotation;
                if (rFoot != null) origRFootWorld = rFoot.rotation;

                int sc = 12;
                Vector3 fwdSum = Vector3.zero;
                for (int k = 0; k < sc; k++)
                {
                    pR.SetTime((double)k / sc * Mathf.Max(0.05f, refLowerClip.length));
                    gR.Evaluate(0f);
                    if (hips != null) fwdSum += hips.forward;
                }
                gR.Destroy();
                fwdSum.Normalize();
                // Hips forward pitched downward -> positive X Euler rotation
                avgHipsPitchDeg = Mathf.Atan2(-fwdSum.y, Mathf.Max(1e-4f, fwdSum.z)) * Mathf.Rad2Deg;

                origBodyRot = new Quaternion(
                    refCurveMap.TryGetValue("RootQ.x", out var crx) ? crx.Evaluate(0f) : 0f,
                    refCurveMap.TryGetValue("RootQ.y", out var cry) ? cry.Evaluate(0f) : 0f,
                    refCurveMap.TryGetValue("RootQ.z", out var crz) ? crz.Evaluate(0f) : 0f,
                    refCurveMap.TryGetValue("RootQ.w", out var crw) ? crw.Evaluate(0f) : 1f).normalized;
                origLGoalQ = new Quaternion(
                    refCurveMap.TryGetValue("LeftFootQ.x", out var clx) ? clx.Evaluate(0f) : 0f,
                    refCurveMap.TryGetValue("LeftFootQ.y", out var cly) ? cly.Evaluate(0f) : 0f,
                    refCurveMap.TryGetValue("LeftFootQ.z", out var clz) ? clz.Evaluate(0f) : 0f,
                    refCurveMap.TryGetValue("LeftFootQ.w", out var clw) ? clw.Evaluate(0f) : 1f).normalized;
                origRGoalQ = new Quaternion(
                    refCurveMap.TryGetValue("RightFootQ.x", out var crfx) ? crfx.Evaluate(0f) : 0f,
                    refCurveMap.TryGetValue("RightFootQ.y", out var crfy) ? crfy.Evaluate(0f) : 0f,
                    refCurveMap.TryGetValue("RightFootQ.z", out var crfz) ? crfz.Evaluate(0f) : 0f,
                    refCurveMap.TryGetValue("RightFootQ.w", out var crfw) ? crfw.Evaluate(0f) : 1f).normalized;
            }

            // Build new clip by writing:
            //  - Lower body & FootIK seeds: constant averaged values from reference Kneel/Seiza clip (symmetrized)
            //  - Spine/Chest/Neck/Head: clean symmetric approved base + damped VMD torso rhythm
            //  - Shoulders, Arms, Forearms, Hands, Fingers: exact seamless-looped VMD curves (optional stroke gain)
            var clip = new AnimationClip { name = newName, frameRate = fps };

            // Union of all Animator property names from reference & VMD clips
            var allProps = new HashSet<string>(refCurveMap.Keys);
            foreach (var k in vmdCurveMap.Keys) allProps.Add(k);

            bool IsArmOrHandProp(string p)
            {
                return p.StartsWith("Left Shoulder", StringComparison.Ordinal) ||
                       p.StartsWith("Right Shoulder", StringComparison.Ordinal) ||
                       p.StartsWith("Left Arm", StringComparison.Ordinal) ||
                       p.StartsWith("Right Arm", StringComparison.Ordinal) ||
                       p.StartsWith("Left Forearm", StringComparison.Ordinal) ||
                       p.StartsWith("Right Forearm", StringComparison.Ordinal) ||
                       p.StartsWith("Left Hand", StringComparison.Ordinal) ||
                       p.StartsWith("Right Hand", StringComparison.Ordinal) ||
                       p.StartsWith("LeftHand.", StringComparison.Ordinal) ||
                       p.StartsWith("RightHand.", StringComparison.Ordinal);
            }

            // Helper: extract seamless periodic sample array from VMD curve over [startFrame..endFrame]
            float[] SampleVmdSeamless(AnimationCurve c, float gainAroundMean)
            {
                float[] raw = new float[numFrames + 1];
                float mean = 0f;
                for (int i = 0; i <= numFrames; i++)
                {
                    float vt = (startFrame + i) / Mathf.Max(1f, vmdClip.frameRate);
                    raw[i] = c.Evaluate(vt);
                    if (i < numFrames) mean += raw[i];
                }
                mean /= numFrames;

                // Blend tail 4 frames smoothly so raw[numFrames] == raw[0] with zero seam jerk
                float deltaEnd = raw[0] - raw[numFrames];
                int blendLen = Mathf.Min(5, numFrames / 4);
                for (int k = 0; k <= blendLen; k++)
                {
                    int idx = numFrames - blendLen + k;
                    float w = 0.5f - 0.5f * Mathf.Cos(Mathf.PI * k / blendLen);
                    raw[idx] += deltaEnd * w;
                }
                raw[numFrames] = raw[0];

                if (Mathf.Abs(gainAroundMean - 1f) > 1e-4f)
                {
                    for (int i = 0; i <= numFrames; i++)
                        raw[i] = Mathf.Clamp(mean + (raw[i] - mean) * gainAroundMean, -1.0f, 1.0f);
                }
                return raw;
            }

            // Precompute damped VMD Spine Front-Back delta if requested
            float[] vmdSpineFbDelta = new float[numFrames + 1];
            if (torsoRhythmScale > 1e-4f && vmdCurveMap.TryGetValue("Spine Front-Back", out var cVmdSpFb))
            {
                float[] spRaw = SampleVmdSeamless(cVmdSpFb, 1.0f);
                float spMean = 0f;
                for (int i = 0; i < numFrames; i++) spMean += spRaw[i];
                spMean /= numFrames;
                for (int i = 0; i <= numFrames; i++)
                    vmdSpineFbDelta[i] = (spRaw[i] - spMean) * torsoRhythmScale;
            }

            // Symmetrize reference leg averages so left/right legs sit identically on floor
            float symUL_FB = 0.5f * (GetMean(refMeans, "Left Upper Leg Front-Back", -0.165f) + GetMean(refMeans, "Right Upper Leg Front-Back", -0.165f));
            float symUL_IO = 0.5f * (Mathf.Abs(GetMean(refMeans, "Left Upper Leg In-Out", -0.036f)) + Mathf.Abs(GetMean(refMeans, "Right Upper Leg In-Out", 0.036f)));
            float symUL_Tw = 0.5f * (Mathf.Abs(GetMean(refMeans, "Left Upper Leg Twist In-Out", 0.030f)) + Mathf.Abs(GetMean(refMeans, "Right Upper Leg Twist In-Out", -0.030f)));
            float symLL_St = 0.5f * (GetMean(refMeans, "Left Lower Leg Stretch", -0.395f) + GetMean(refMeans, "Right Lower Leg Stretch", -0.395f));
            float symFt_UD = 0.5f * (GetMean(refMeans, "Left Foot Up-Down", -0.150f) + GetMean(refMeans, "Right Foot Up-Down", -0.150f));
            float symFt_Tw = 0.5f * (Mathf.Abs(GetMean(refMeans, "Left Foot Twist In-Out", 0.020f)) + Mathf.Abs(GetMean(refMeans, "Right Foot Twist In-Out", -0.020f)));
            float symTo_UD = 0.5f * (GetMean(refMeans, "Left Toes Up-Down", -1.0f) + GetMean(refMeans, "Right Toes Up-Down", -1.0f));

            foreach (string prop in allProps)
            {
                // Skip non-muscle numeric/legacy attributes if any
                if (int.TryParse(prop, out _)) continue;
                var binding = EditorCurveBinding.FloatCurve("", typeof(Animator), prop);
                var keys = new Keyframe[numFrames + 1];

                if (IsArmOrHandProp(prop) && vmdCurveMap.TryGetValue(prop, out var cVmd))
                {
                    bool isFinger = prop.StartsWith("LeftHand.", StringComparison.Ordinal) || prop.StartsWith("RightHand.", StringComparison.Ordinal);
                    float gain = isFinger ? 1.0f : armStrokeGain;
                    float[] vals = SampleVmdSeamless(cVmd, gain);
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], vals[i]);
                }
                else if (prop == "Spine Front-Back")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], overrideSpineFB + vmdSpineFbDelta[i]);
                }
                else if (prop == "Chest Front-Back")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], overrideChestFB);
                }
                else if (prop == "Spine Left-Right" || prop == "Spine Twist Left-Right" ||
                         prop == "Chest Left-Right" || prop == "Chest Twist Left-Right" ||
                         prop == "UpperChest Front-Back" || prop == "UpperChest Left-Right" || prop == "UpperChest Twist Left-Right" ||
                         prop == "Neck Tilt Left-Right" || prop == "Neck Turn Left-Right" ||
                         prop == "Head Tilt Left-Right" || prop == "Head Turn Left-Right" ||
                         prop == "Left Lower Leg Twist In-Out" || prop == "Right Lower Leg Twist In-Out")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], 0f);
                }
                else if (prop == "Neck Nod Down-Up")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], overrideNeckNod);
                }
                else if (prop == "Head Nod Down-Up")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], overrideHeadNod);
                }
                else if (prop == "Left Upper Leg Front-Back" || prop == "Right Upper Leg Front-Back")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], symUL_FB);
                }
                else if (prop == "Left Upper Leg In-Out")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], -symUL_IO);
                }
                else if (prop == "Right Upper Leg In-Out")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], +symUL_IO);
                }
                else if (prop == "Left Upper Leg Twist In-Out")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], +symUL_Tw);
                }
                else if (prop == "Right Upper Leg Twist In-Out")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], -symUL_Tw);
                }
                else if (prop == "Left Lower Leg Stretch" || prop == "Right Lower Leg Stretch")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], symLL_St);
                }
                else if (prop == "Left Foot Up-Down" || prop == "Right Foot Up-Down")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], symFt_UD);
                }
                else if (prop == "Left Foot Twist In-Out")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], +symFt_Tw);
                }
                else if (prop == "Right Foot Twist In-Out")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], -symFt_Tw);
                }
                else if (prop == "Left Toes Up-Down" || prop == "Right Toes Up-Down")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], symTo_UD);
                }
                else if (prop.StartsWith("RootQ.", StringComparison.Ordinal) || prop.StartsWith("RootT.", StringComparison.Ordinal) ||
                         prop.StartsWith("LeftFoot", StringComparison.Ordinal) || prop.StartsWith("RightFoot", StringComparison.Ordinal))
                {
                    float v0 = refCurveMap.TryGetValue(prop, out var cR) ? cR.Evaluate(0f) : (prop.EndsWith(".w") ? 1f : 0f);
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], v0);
                }
                else
                {
                    float vMean = GetMean(refMeans, prop, 0f);
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], vMean);
                }

                SetSmoothCurve(clip, binding, keys);
            }

            // Optional in-phase alternating upward shoulder & arm pump (exact Seiza_003 lesson applied to L/R alternating phases!)
            // Extract true normalized hand-Y phase uL(t), uR(t) in [-1, +1] via PlayableGraph so polarity is 100% guaranteed in-phase!
            if (upwardShoulderPump > 1e-4f || upwardArmPump > 1e-4f)
            {
                Transform lHandT = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform rHandT = animator.GetBoneTransform(HumanBodyBones.RightHand);
                Transform chestForPhase = animator.GetBoneTransform(HumanBodyBones.Chest);
                if (lHandT != null && rHandT != null && chestForPhase != null)
                {
                    float[] lY = new float[numFrames + 1];
                    float[] rY = new float[numFrames + 1];
                    var gPh = PlayableGraph.Create("VmdHandPhase"); gPh.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var oPh = AnimationPlayableOutput.Create(gPh, "Anim", animator);
                    var pPh = AnimationClipPlayable.Create(gPh, clip); pPh.SetApplyFootIK(false); pPh.SetApplyPlayableIK(false);
                    oPh.SetSourcePlayable(pPh); gPh.Play();
                    for (int i = 0; i <= numFrames; i++)
                    {
                        pPh.SetTime(sampleTimes[i]); gPh.Evaluate(0f);
                        lY[i] = chestForPhase.InverseTransformPoint(lHandT.position).y;
                        rY[i] = chestForPhase.InverseTransformPoint(rHandT.position).y;
                    }
                    gPh.Destroy();

                    float[] SmoothNormSinPhase(float[] arr)
                    {
                        // Extract clean fundamental periodic phase (zero high-frequency harmonics -> silky smooth turnaround!)
                        int Np = arr.Length - 1;
                        float lo = arr.Min(), hi = arr.Max();
                        float half = Mathf.Max(1e-5f, (hi - lo) * 0.5f);
                        float mid = 0.5f * (lo + hi);
                        float[] norm = new float[Np];
                        for (int i = 0; i < Np; i++) norm[i] = Mathf.Clamp((arr[i] - mid) / half, -1f, 1f);

                        // Periodic 3-tap binomial smoothing (3 passes) removes VMD keyframe corners while preserving phase & loop continuity!
                        for (int pass = 0; pass < 3; pass++)
                        {
                            float[] next = new float[Np];
                            for (int i = 0; i < Np; i++)
                                next[i] = 0.25f * norm[(i - 1 + Np) % Np] + 0.50f * norm[i] + 0.25f * norm[(i + 1) % Np];
                            norm = next;
                        }
                        float maxA = Mathf.Max(1e-4f, norm.Max(v => Mathf.Abs(v)));
                        float[] u = new float[arr.Length];
                        for (int i = 0; i < Np; i++) u[i] = norm[i] / maxA;
                        u[Np] = u[0];
                        return u;
                    }
                    float[] uL = SmoothNormSinPhase(lY);
                    float[] uR = SmoothNormSinPhase(rY);

                    void AddSmoothPumpCurve(string propName, float[] uPhase, float amp, float dcUpBias, float clampLo, float clampHi)
                    {
                        if (Mathf.Abs(amp) < 1e-5f) return;
                        var b = EditorCurveBinding.FloatCurve("", typeof(Animator), propName);
                        var c = AnimationUtility.GetEditorCurve(clip, b);
                        if (c == null) return;
                        var ks = new Keyframe[numFrames + 1];
                        for (int i = 0; i <= numFrames; i++)
                        {
                            // Pure linear-harmonic wave + constant DC upward shift (ZERO quadratic harmonics -> silky turnaround!)
                            float delta = amp * (uPhase[i] + dcUpBias);
                            float v = Mathf.Clamp(c.Evaluate(sampleTimes[i]) + delta, clampLo, clampHi);
                            ks[i] = new Keyframe(sampleTimes[i], v);
                        }
                        ks[numFrames] = new Keyframe(sampleTimes[numFrames], ks[0].value);
                        SetSmoothCurve(clip, b, ks);
                    }

                    AddSmoothPumpCurve("Left Shoulder Down-Up",  uL, upwardShoulderPump, 0.35f, -0.45f, 0.85f);
                    AddSmoothPumpCurve("Right Shoulder Down-Up", uR, upwardShoulderPump, 0.35f, -0.45f, 0.85f);
                    AddSmoothPumpCurve("Left Arm Down-Up",       uL, upwardArmPump,      0.30f, -0.95f, 0.60f);
                    AddSmoothPumpCurve("Right Arm Down-Up",      uR, upwardArmPump,      0.30f, -0.95f, 0.60f);
                    AddSmoothPumpCurve("Left Forearm Stretch",   uL, -upwardArmPump * 0.65f, 0.25f, -0.95f, 0.20f);
                    AddSmoothPumpCurve("Right Forearm Stretch",  uR, -upwardArmPump * 0.65f, 0.25f, -0.95f, 0.20f);

                    // Natural alternating ribcage tilt (lifts active breast with ZERO skin strain!) + head level counter
                    if (chestRollPump > 1e-4f)
                    {
                        float[] uDiff = new float[numFrames + 1];
                        for (int i = 0; i <= numFrames; i++) uDiff[i] = 0.5f * (uL[i] - uR[i]);
                        // Positive Chest Left-Right tilts torso right -> raises Left breast; negative raises Right breast
                    AddSmoothPumpCurve("Chest Left-Right", uDiff, +chestRollPump, 0.0f, -0.30f, 0.30f);
                    AddSmoothPumpCurve("Neck Tilt Left-Right", uDiff, -chestRollPump * 0.55f, 0.0f, -0.30f, 0.30f);
                    AddSmoothPumpCurve("Head Tilt Left-Right", uDiff, -chestRollPump * 0.45f, 0.0f, -0.30f, 0.30f);
                    }
                }
            }

            // Configure loop & bake-into-pose settings BEFORE Pass A/B/C so RootT/RootQ evaluate directly in PlayableGraph!
            var preSettings = AnimationUtility.GetAnimationClipSettings(clip);
            preSettings.loopTime = true;
            preSettings.loopBlend = false;
            preSettings.keepOriginalOrientation = true;
            preSettings.keepOriginalPositionY = true;
            preSettings.keepOriginalPositionXZ = true;
            AnimationUtility.SetAnimationClipSettings(clip, preSettings);

            // Closed-loop Lower-Body Lock Solver (Identical high-precision solver for BOTH Kneel & Seiza!)
            float hScale = Mathf.Max(0.1f, animator.humanScale);
            var bRootTx = EditorCurveBinding.FloatCurve("", typeof(Animator), "RootT.x");
            var bRootTy = EditorCurveBinding.FloatCurve("", typeof(Animator), "RootT.y");
            var bRootTz = EditorCurveBinding.FloatCurve("", typeof(Animator), "RootT.z");
            var bRootQx = EditorCurveBinding.FloatCurve("", typeof(Animator), "RootQ.x");
            var bRootQy = EditorCurveBinding.FloatCurve("", typeof(Animator), "RootQ.y");
            var bRootQz = EditorCurveBinding.FloatCurve("", typeof(Animator), "RootQ.z");
            var bRootQw = EditorCurveBinding.FloatCurve("", typeof(Animator), "RootQ.w");
            var bLUL_FB = EditorCurveBinding.FloatCurve("", typeof(Animator), "Left Upper Leg Front-Back");
            var bRUL_FB = EditorCurveBinding.FloatCurve("", typeof(Animator), "Right Upper Leg Front-Back");

            float lockedHipsPitchDeg = float.IsNaN(overrideHipsPitchDeg) ? avgHipsPitchDeg : overrideHipsPitchDeg;
            Quaternion targetHipsRot = Quaternion.Euler(lockedHipsPitchDeg, 0f, 0f);
            var newBodyRotAtTime = new Quaternion[sampleTimes.Length];
            var tmpBake = new Mesh();

            // Pass A: Lock Hips rotation + auto-level shins dead-flat on floor (0.0 deg)
            int shinPasses = levelShinToFloor ? 3 : 1;
            float curUL_FB = symUL_FB;
            for (int pass = 0; pass < shinPasses; pass++)
            {
                for (int iter = 0; iter < 2; iter++)
                {
                    var cRQx = AnimationUtility.GetEditorCurve(clip, bRootQx);
                    var cRQy = AnimationUtility.GetEditorCurve(clip, bRootQy);
                    var cRQz = AnimationUtility.GetEditorCurve(clip, bRootQz);
                    var cRQw = AnimationUtility.GetEditorCurve(clip, bRootQw);
                    var kRQx = new Keyframe[sampleTimes.Length]; var kRQy = new Keyframe[sampleTimes.Length];
                    var kRQz = new Keyframe[sampleTimes.Length]; var kRQw = new Keyframe[sampleTimes.Length];

                    var gH = PlayableGraph.Create("VmdLockHips"); gH.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var oH = AnimationPlayableOutput.Create(gH, "Anim", animator);
                    var pH = AnimationClipPlayable.Create(gH, clip); pH.SetApplyFootIK(false); pH.SetApplyPlayableIK(false);
                    oH.SetSourcePlayable(pH); gH.Play();

                    Quaternion prevQ = Quaternion.identity;
                    for (int i = 0; i < sampleTimes.Length; i++)
                    {
                        float t = sampleTimes[i]; pH.SetTime(t); gH.Evaluate(0f);
                        Quaternion curRQ = new Quaternion(cRQx.Evaluate(t), cRQy.Evaluate(t), cRQz.Evaluate(t), cRQw.Evaluate(t)).normalized;
                        Quaternion corr = targetHipsRot * Quaternion.Inverse(hips.rotation);
                        Quaternion nextQ = (corr * curRQ).normalized;
                        if (i > 0 && Quaternion.Dot(prevQ, nextQ) < 0f) nextQ = new Quaternion(-nextQ.x, -nextQ.y, -nextQ.z, -nextQ.w);
                        prevQ = nextQ;
                        kRQx[i] = new Keyframe(t, nextQ.x); kRQy[i] = new Keyframe(t, nextQ.y);
                        kRQz[i] = new Keyframe(t, nextQ.z); kRQw[i] = new Keyframe(t, nextQ.w);
                        newBodyRotAtTime[i] = nextQ;
                    }
                    gH.Destroy();

                    SetSmoothCurve(clip, bRootQx, kRQx); SetSmoothCurve(clip, bRootQy, kRQy);
                    SetSmoothCurve(clip, bRootQz, kRQz); SetSmoothCurve(clip, bRootQw, kRQw);
                }

                if (pass < shinPasses - 1 && levelShinToFloor && lFoot != null && lLower != null)
                {
                    var gS = PlayableGraph.Create("VmdLevelShin"); gS.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var oS = AnimationPlayableOutput.Create(gS, "Anim", animator);
                    var pS = AnimationClipPlayable.Create(gS, clip); pS.SetApplyFootIK(false); pS.SetApplyPlayableIK(false);
                    oS.SetSourcePlayable(pS); gS.Play();
                    pS.SetTime(0f); gS.Evaluate(0f);
                    Vector3 shinDir = (lFoot.position - lLower.position).normalized;
                    float shinElDeg = Mathf.Asin(Mathf.Clamp(shinDir.y, -1f, 1f)) * Mathf.Rad2Deg;
                    gS.Destroy();
                    curUL_FB = Mathf.Clamp(curUL_FB - shinElDeg / 90f, -0.96f, 0.45f);
                    var kUL = new Keyframe[sampleTimes.Length];
                    for (int i = 0; i < sampleTimes.Length; i++) kUL[i] = new Keyframe(sampleTimes[i], curUL_FB);
                    SetSmoothCurve(clip, bLUL_FB, kUL);
                    SetSmoothCurve(clip, bRUL_FB, kUL);
                }
            }

            // Pass B: Lock Knee midpoint world position on EVERY frame (0.0mm wobble!) + ground lowest mesh to y = 0.000m
            for (int iter = 0; iter < 4; iter++)
            {
                var cTx = AnimationUtility.GetEditorCurve(clip, bRootTx);
                var cTy = AnimationUtility.GetEditorCurve(clip, bRootTy);
                var cTz = AnimationUtility.GetEditorCurve(clip, bRootTz);
                var kTx = new Keyframe[sampleTimes.Length]; var kTy = new Keyframe[sampleTimes.Length]; var kTz = new Keyframe[sampleTimes.Length];

                var gP = PlayableGraph.Create("VmdLockKnee"); gP.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var oP = AnimationPlayableOutput.Create(gP, "Anim", animator);
                var pP = AnimationClipPlayable.Create(gP, clip); pP.SetApplyFootIK(false); pP.SetApplyPlayableIK(false);
                oP.SetSourcePlayable(pP); gP.Play();

                Vector3 targetKneeMid = Vector3.zero;
                for (int i = 0; i < sampleTimes.Length; i++)
                {
                    float t = sampleTimes[i]; pP.SetTime(t); gP.Evaluate(0f);
                    Vector3 km = (lLower.position + rLower.position) * 0.5f;
                    if (i == 0)
                    {
                        float groundShiftY = 0f;
                        if (iter == 0 && bodySmr != null)
                        {
                            bool prevRecalc = bodySmr.forceMatrixRecalculationPerRender;
                            bodySmr.forceMatrixRecalculationPerRender = true;
                            bodySmr.BakeMesh(tmpBake);
                            bodySmr.forceMatrixRecalculationPerRender = prevRecalc;
                            float minY0 = float.MaxValue;
                            var l2w = bodySmr.transform.localToWorldMatrix;
                            foreach (var v in tmpBake.vertices) { float wy = l2w.MultiplyPoint3x4(v).y; if (wy < minY0) minY0 = wy; }
                            groundShiftY = -minY0;
                        }
                        targetKneeMid = new Vector3(0f, km.y + groundShiftY, 0.06f);
                    }
                    Vector3 errW = targetKneeMid - km;
                    kTx[i] = new Keyframe(t, cTx.Evaluate(t) + errW.x / hScale);
                    kTy[i] = new Keyframe(t, cTy.Evaluate(t) + errW.y / hScale);
                    kTz[i] = new Keyframe(t, cTz.Evaluate(t) + errW.z / hScale);
                }
                gP.Destroy();

                    kTx[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kTx[0].value);
                    kTy[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kTy[0].value);
                    kTz[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kTz[0].value);
                    SetSmoothCurve(clip, bRootTx, kTx);
                    SetSmoothCurve(clip, bRootTy, kTy);
                    SetSmoothCurve(clip, bRootTz, kTz);
            }

            // Pass C: Closed-loop FootIK Goal (LeftFootQ/T, RightFootQ/T) synchronization so IK ON == IK OFF (0.0mm)
            {
                var fkLPos = new Vector3[sampleTimes.Length];
                var fkRPos = new Vector3[sampleTimes.Length];
                var newLQx = new Keyframe[sampleTimes.Length]; var newLQy = new Keyframe[sampleTimes.Length];
                var newLQz = new Keyframe[sampleTimes.Length]; var newLQw = new Keyframe[sampleTimes.Length];
                var newRQx = new Keyframe[sampleTimes.Length]; var newRQy = new Keyframe[sampleTimes.Length];
                var newRQz = new Keyframe[sampleTimes.Length]; var newRQw = new Keyframe[sampleTimes.Length];

                var gFK = PlayableGraph.Create("VmdFootFK"); gFK.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var oFK = AnimationPlayableOutput.Create(gFK, "Anim", animator);
                var pFK = AnimationClipPlayable.Create(gFK, clip); pFK.SetApplyFootIK(false); pFK.SetApplyPlayableIK(false);
                oFK.SetSourcePlayable(pFK); gFK.Play();

                Quaternion prevL = Quaternion.identity, prevR = Quaternion.identity;
                for (int i = 0; i < sampleTimes.Length; i++)
                {
                    float t = sampleTimes[i]; pFK.SetTime(t); gFK.Evaluate(0f);
                    fkLPos[i] = lFoot.position; fkRPos[i] = rFoot.position;
                    Quaternion invNewB = Quaternion.Inverse(newBodyRotAtTime[i]);
                    Quaternion qL = ((invNewB * (lFoot.rotation * Quaternion.Inverse(origLFootWorld)) * origBodyRot) * origLGoalQ).normalized;
                    Quaternion qR = ((invNewB * (rFoot.rotation * Quaternion.Inverse(origRFootWorld)) * origBodyRot) * origRGoalQ).normalized;
                    if (i > 0 && Quaternion.Dot(prevL, qL) < 0f) qL = new Quaternion(-qL.x, -qL.y, -qL.z, -qL.w);
                    if (i > 0 && Quaternion.Dot(prevR, qR) < 0f) qR = new Quaternion(-qR.x, -qR.y, -qR.z, -qR.w);
                    prevL = qL; prevR = qR;
                    newLQx[i] = new Keyframe(t, qL.x); newLQy[i] = new Keyframe(t, qL.y);
                    newLQz[i] = new Keyframe(t, qL.z); newLQw[i] = new Keyframe(t, qL.w);
                    newRQx[i] = new Keyframe(t, qR.x); newRQy[i] = new Keyframe(t, qR.y);
                    newRQz[i] = new Keyframe(t, qR.z); newRQw[i] = new Keyframe(t, qR.w);
                }
                gFK.Destroy();

                SetSmoothCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), "LeftFootQ.x"), newLQx);
                SetSmoothCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), "LeftFootQ.y"), newLQy);
                SetSmoothCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), "LeftFootQ.z"), newLQz);
                SetSmoothCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), "LeftFootQ.w"), newLQw);
                SetSmoothCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), "RightFootQ.x"), newRQx);
                SetSmoothCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), "RightFootQ.y"), newRQy);
                SetSmoothCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), "RightFootQ.z"), newRQz);
                SetSmoothCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), "RightFootQ.w"), newRQw);

                var bLTx = EditorCurveBinding.FloatCurve("", typeof(Animator), "LeftFootT.x");
                var bLTy = EditorCurveBinding.FloatCurve("", typeof(Animator), "LeftFootT.y");
                var bLTz = EditorCurveBinding.FloatCurve("", typeof(Animator), "LeftFootT.z");
                var bRTx = EditorCurveBinding.FloatCurve("", typeof(Animator), "RightFootT.x");
                var bRTy = EditorCurveBinding.FloatCurve("", typeof(Animator), "RightFootT.y");
                var bRTz = EditorCurveBinding.FloatCurve("", typeof(Animator), "RightFootT.z");

                for (int iter = 0; iter < 6; iter++)
                {
                    var cLTx = AnimationUtility.GetEditorCurve(clip, bLTx); var cLTy = AnimationUtility.GetEditorCurve(clip, bLTy); var cLTz = AnimationUtility.GetEditorCurve(clip, bLTz);
                    var cRTx = AnimationUtility.GetEditorCurve(clip, bRTx); var cRTy = AnimationUtility.GetEditorCurve(clip, bRTy); var cRTz = AnimationUtility.GetEditorCurve(clip, bRTz);
                    var kLTx = new Keyframe[sampleTimes.Length]; var kLTy = new Keyframe[sampleTimes.Length]; var kLTz = new Keyframe[sampleTimes.Length];
                    var kRTx = new Keyframe[sampleTimes.Length]; var kRTy = new Keyframe[sampleTimes.Length]; var kRTz = new Keyframe[sampleTimes.Length];

                    var gIK = PlayableGraph.Create("VmdSyncFootT"); gIK.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var oIK = AnimationPlayableOutput.Create(gIK, "Anim", animator);
                    var pIK = AnimationClipPlayable.Create(gIK, clip); pIK.SetApplyFootIK(true); pIK.SetApplyPlayableIK(false);
                    oIK.SetSourcePlayable(pIK); gIK.Play();
                    for (int i = 0; i < sampleTimes.Length; i++)
                    {
                        float t = sampleTimes[i]; pIK.SetTime(t); gIK.Evaluate(0f);
                        Quaternion invB = Quaternion.Inverse(newBodyRotAtTime[i]);
                        Vector3 errL = invB * (fkLPos[i] - lFoot.position) / hScale;
                        Vector3 errR = invB * (fkRPos[i] - rFoot.position) / hScale;
                        kLTx[i] = new Keyframe(t, cLTx.Evaluate(t) + errL.x);
                        kLTy[i] = new Keyframe(t, cLTy.Evaluate(t) + errL.y);
                        kLTz[i] = new Keyframe(t, cLTz.Evaluate(t) + errL.z);
                        kRTx[i] = new Keyframe(t, cRTx.Evaluate(t) + errR.x);
                        kRTy[i] = new Keyframe(t, cRTy.Evaluate(t) + errR.y);
                        kRTz[i] = new Keyframe(t, cRTz.Evaluate(t) + errR.z);
                    }
                    gIK.Destroy();

                    kLTx[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kLTx[0].value);
                    kLTy[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kLTy[0].value);
                    kLTz[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kLTz[0].value);
                    kRTx[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kRTx[0].value);
                    kRTy[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kRTy[0].value);
                    kRTz[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kRTz[0].value);
                    SetSmoothCurve(clip, bLTx, kLTx); SetSmoothCurve(clip, bLTy, kLTy); SetSmoothCurve(clip, bLTz, kLTz);
                    SetSmoothCurve(clip, bRTx, kRTx); SetSmoothCurve(clip, bRTy, kRTy); SetSmoothCurve(clip, bRTz, kRTz);
                }
            }

            // Re-affirm clean loop settings (already seamless: first == last on every curve, no loopBlend offset needed)
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.loopBlend = false;
            settings.keepOriginalOrientation = true;
            settings.keepOriginalPositionY = true;
            settings.keepOriginalPositionXZ = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            if (File.Exists(Path.GetFullPath(Path.Combine(Application.dataPath, "..", outAssetPath))))
                AssetDatabase.DeleteAsset(outAssetPath);
            AssetDatabase.CreateAsset(clip, outAssetPath);

            // Lower-body lock verification (FootIK=ON vs OFF)
            {
                var gV = PlayableGraph.Create("VmdVerifyLower"); gV.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var oV = AnimationPlayableOutput.Create(gV, "Anim", animator);
                var pV = AnimationClipPlayable.Create(gV, clip); pV.SetApplyFootIK(true); pV.SetApplyPlayableIK(false);
                oV.SetSourcePlayable(pV); gV.Play();

                Transform chestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                Transform headT  = animator.GetBoneTransform(HumanBodyBones.Head);
                float chestBackDeg = 0f, headUpDeg = 0f;
                Quaternion hipsRot0 = Quaternion.identity;
                Vector3 kneeMid0 = Vector3.zero;
                float maxHipsDriftDeg = 0f, maxKneeDriftMm = 0f, shinEl0 = 0f, minMeshY = float.MaxValue;
                for (int i = 0; i < sampleTimes.Length; i++)
                {
                    pV.SetTime(sampleTimes[i]); gV.Evaluate(0f);
                    Vector3 km = (lLower.position + rLower.position) * 0.5f;
                    if (i == 0)
                    {
                        hipsRot0 = hips.rotation;
                        kneeMid0 = km;
                        Vector3 sd = (lFoot.position - lLower.position).normalized;
                        shinEl0 = Mathf.Asin(Mathf.Clamp(sd.y, -1f, 1f)) * Mathf.Rad2Deg;
                        if (chestT != null)
                            chestBackDeg = Mathf.Atan2(-chestT.up.z, Mathf.Max(1e-4f, chestT.up.y)) * Mathf.Rad2Deg;
                        if (headT != null)
                            headUpDeg = Mathf.Asin(Mathf.Clamp(headT.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                        if (bodySmr != null)
                        {
                            bool prevR = bodySmr.forceMatrixRecalculationPerRender;
                            bodySmr.forceMatrixRecalculationPerRender = true;
                            bodySmr.BakeMesh(tmpBake);
                            bodySmr.forceMatrixRecalculationPerRender = prevR;
                            var l2w = bodySmr.transform.localToWorldMatrix;
                            foreach (var v in tmpBake.vertices) { float wy = l2w.MultiplyPoint3x4(v).y; if (wy < minMeshY) minMeshY = wy; }
                        }
                    }
                    maxHipsDriftDeg = Mathf.Max(maxHipsDriftDeg, Quaternion.Angle(hipsRot0, hips.rotation));
                    maxKneeDriftMm = Mathf.Max(maxKneeDriftMm, Vector3.Distance(kneeMid0, km) * 1000f);
                }
                gV.Destroy();

                // Also check FK (FootIK=OFF) knee drift to distinguish FK vs FootIK residual
                float maxKneeDriftFkMm = 0f;
                {
                    var gVF = PlayableGraph.Create("VmdVerifyLowerFK"); gVF.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var oVF = AnimationPlayableOutput.Create(gVF, "Anim", animator);
                    var pVF = AnimationClipPlayable.Create(gVF, clip); pVF.SetApplyFootIK(false); pVF.SetApplyPlayableIK(false);
                    oVF.SetSourcePlayable(pVF); gVF.Play();
                    Vector3 kmFk0 = Vector3.zero;
                    for (int i = 0; i < sampleTimes.Length; i++)
                    {
                        pVF.SetTime(sampleTimes[i]); gVF.Evaluate(0f);
                        Vector3 km = (lLower.position + rLower.position) * 0.5f;
                        if (i == 0) kmFk0 = km;
                        maxKneeDriftFkMm = Mathf.Max(maxKneeDriftFkMm, Vector3.Distance(kmFk0, km) * 1000f);
                    }
                    gVF.Destroy();
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "VMD_LOWER_LOCK[{0}]: Len={1:F3}s Frames={2} HipsPitch={3:F1}deg ChestBackTilt={4:+0.0;-0.0}deg HeadUp={5:+0.0;-0.0}deg HipsRotDrift={6:F3}deg KneeDrift(IK={7:F2},FK={8:F2}mm) ShinEl={9:F2}deg MinMeshY={10:F4}m",
                    newName, clip.length, numFrames, lockedHipsPitchDeg, chestBackDeg, headUpDeg, maxHipsDriftDeg, maxKneeDriftMm, maxKneeDriftFkMm, shinEl0, minMeshY));
            }

            UnityEngine.Object.DestroyImmediate(tmpBake);
            return clip;
        }

        private static string RunVmdDerivedFullInteractionDiagnostic(
            GameObject go,
            AnimationClip clip,
            string label,
            bool isSeiza,
            float liftFollowGain,
            float underLiftMeters = 0.015f)
        {
            var anim = go.GetComponentInChildren<Animator>(true);
            var sb = go.GetComponentInChildren<SoftBodyBreastController>(true);
            var handRig = go.GetComponentInChildren<SelfHandBreastRigController>(true);
            var gpz = go.GetComponentInChildren<GPZOpenXRContactBridge>(true);
            var springBones = go.GetComponentsInChildren<VRM.VRMSpringBone>(true);
            var bodySmr = FindBodySkinnedMesh(go);
            if (anim == null || sb == null || handRig == null || bodySmr == null)
                return $"{{\"variant\":\"{go.name}\",\"clip\":\"{label}\",\"error\":\"missing_component\"}}";

            anim.enabled = true;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            foreach (var sp in springBones)
            {
                if (sp == null) continue;
                sp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual;
                sp.Setup(force: true);
            }
            sb.EnsurePreset();
            sb.ApplyBodyShape();
            sb.SyncSpringBoneFromPreset();
            sb.ResetSimulationState();
            sb.StepSoftBody(1f / 30f);
            handRig.CacheReferences();
            handRig.CalibrateSurfaceSockets(true);
            if (gpz != null) { gpz.CacheReferences(); gpz.CalibrateCleavageSockets(true); }

            // Collect breast vertices (weight >= 0.25 for TipVsTop) and canonical SINGLE-BREAST edges
            // (matching MotionAnimatorIntegrationTool PHASE_STRAIN: Left breast alone wL>=0.35 so anti-phase
            // L-vs-R cleavage midline shear is not miscounted as single-breast tearing!)
            var breastVerts = new List<int>();
            var restEdges = new List<(int a, int b, float restLen)>();
            var tmpMesh = new Mesh();
            bool prevRecalc = bodySmr.forceMatrixRecalculationPerRender;
            bodySmr.forceMatrixRecalculationPerRender = true;
            if (bodySmr.sharedMesh != null && sb.breastLeft != null && sb.breastRight != null)
            {
                var bones = bodySmr.bones;
                var bLSet = new HashSet<int>();
                var bRSet = new HashSet<int>();
                var tL = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                var tR = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] == null) continue;
                    if (tL.Contains(bones[bi])) bLSet.Add(bi);
                    if (tR.Contains(bones[bi])) bRSet.Add(bi);
                }
                var bws = bodySmr.sharedMesh.boneWeights;
                var inLeftOnly = new bool[bws.Length];
                for (int vi = 0; vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    float wL = (bLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                               (bLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wR = (bRSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bRSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                               (bRSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bRSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wL + wR >= 0.25f) breastVerts.Add(vi);
                    if (wL >= 0.35f && wR < 0.05f) inLeftOnly[vi] = true;
                }
                bodySmr.BakeMesh(tmpMesh);
                var rv = tmpMesh.vertices;
                var tris = bodySmr.sharedMesh.triangles;
                var seenEdge = new HashSet<long>();
                for (int ti = 0; ti < tris.Length; ti += 3)
                {
                    int i0 = tris[ti], i1 = tris[ti + 1], i2 = tris[ti + 2];
                    if (!(inLeftOnly[i0] && inLeftOnly[i1] && inLeftOnly[i2])) continue;
                    int[] pa = { i0, i1, i2 };
                    int[] pb = { i1, i2, i0 };
                    for (int e = 0; e < 3; e++)
                    {
                        int a = Mathf.Min(pa[e], pb[e]), b = Mathf.Max(pa[e], pb[e]);
                        long key = ((long)a << 32) | (uint)b;
                        if (!seenEdge.Add(key)) continue;
                        float rLen = Vector3.Distance(rv[a], rv[b]);
                        if (rLen > 0.004f && restEdges.Count < 1800) restEdges.Add((a, b, rLen));
                    }
                }
            }

            var graph = PlayableGraph.Create("VmdDiag_" + label);
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var animOut = AnimationPlayableOutput.Create(graph, "Anim", anim);
            var playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(true);
            playable.SetApplyPlayableIK(false);
            animOut.SetSourcePlayable(playable);
            graph.Play();

            float dt = 1f / 30f;
            float clipLen = Mathf.Max(0.1f, clip.length);
            int N = 60;

            void ResetRun()
            {
                sb.ResetSimulationState();
                handRig.ResetWeightsImmediate(1.0f, 1.0f, 0.70f, liftFollowGain, 1.0f, underLiftMeters);
                handRig.SetInteractionTargets(1.0f, 1.0f, 0.70f, liftFollowGain, 10f, 1.0f, underLiftMeters, CleavageSocketMode.Normal);
                handRig.ClearJointAngleOverrides();
                for (int w = 0; w < 30; w++)
                {
                    playable.SetTime((w * dt) % clipLen);
                    graph.Evaluate(0f);
                    handRig.StepHandFit(dt);
                    foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                    sb.StepSoftBody(dt);
                }
            }

            // Pass 1: Calibrate exact 13.5cm world-fixed Normal plug (identical to recorder!)
            ResetRun();
            Vector3 sumPos = Vector3.zero, sumDir = Vector3.zero;
            var sampledPos = new Vector3[N];
            for (int f = 0; f < N; f++)
            {
                playable.SetTime(((30 + f) * dt) % clipLen);
                graph.Evaluate(0f);
                handRig.StepHandFit(dt);
                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                sb.StepSoftBody(dt);
                if (gpz != null)
                {
                    gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 spPos, out Vector3 spDir);
                    sampledPos[f] = spPos; sumPos += spPos; sumDir += spDir;
                }
            }
            Vector3 meanPos = sumPos / N;
            Vector3 avgDir = sumDir.sqrMagnitude > 1e-6f ? sumDir.normalized : Vector3.up;
            avgDir.x = 0f;
            if (avgDir.sqrMagnitude < 1e-6f) avgDir = Vector3.up;
            avgDir.Normalize();
            float minProj = 999f;
            for (int f = 0; f < N; f++) minProj = Mathf.Min(minProj, Vector3.Dot(sampledPos[f] - meanPos, avgDir));

            float plugLen = gpz != null ? Mathf.Max(0.10f, gpz.plugLengthMeters) : 0.135f;
            float plugRad = gpz != null ? Mathf.Max(0.010f, gpz.plugRadiusMeters) : 0.017f;
            Vector3 plugBaseW, plugTipW, plugAxisW = avgDir;
            if (isSeiza && gpz != null)
            {
                Vector3 nomBase = meanPos + avgDir * (minProj + 0.008f);
                float wBot = -999f, wMid = -999f, wTop = -999f, wBack = 999f;
                ResetRun();
                for (int f = 0; f < N; f++)
                {
                    playable.SetTime(((30 + f) * dt) % clipLen);
                    graph.Evaluate(0f); handRig.StepHandFit(dt);
                    foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                    sb.StepSoftBody(dt);
                    if (f % 4 == 0)
                    {
                        GPZOpenXRContactBridge.SampleSternumAndLowerCleavageZ(
                            bodySmr, tmpMesh, sb.chestBone, breastVerts,
                            nomBase.x, nomBase.y, plugLen,
                            out float bSt, out float mSt, out float tSt, out float lcFront);
                        if (bSt < 900f && bSt > wBot) wBot = bSt;
                        if (mSt < 900f && mSt > wMid) wMid = mSt;
                        if (tSt < 900f && tSt > wTop) wTop = tSt;
                        if (lcFront > -900f && lcFront < wBack) wBack = lcFront;
                    }
                }
                bool isShallow = sb.rigTuning.breastsCowWeight < 50f;
                GPZOpenXRContactBridge.ComputeForwardTiltedNormalPlug(
                    nomBase.x, nomBase.y, nomBase.z, plugLen, plugRad,
                    wBot, wMid, wTop, wBack,
                    out plugBaseW, out plugTipW, out plugAxisW, 0.012f, isShallow);
            }
            else
            {
                plugBaseW = meanPos + avgDir * (minProj + 0.008f);
                plugTipW  = plugBaseW + avgDir * plugLen;
            }

            // Pass 2: Measure L/R TipY, LR_Corr, MaxAcc, Breast Strain, and exact TipVsCleavTop(PeakUp / Low)!
            ResetRun();
            float[] lTipY = new float[N];
            float[] rTipY = new float[N];
            var lHandPos = new Vector3[N];
            var lElbPos = new Vector3[N];
            Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
            Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform lElb = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);

            float headZMin = float.MaxValue, headZMax = float.MinValue;
            float maxInterOverlapMm = -999f;
            float maxStrain = 1.0f;
            float cleavTopMaxY = float.MinValue, cleavTopMinY = float.MaxValue;
            float centerTopMaxY = float.MinValue, centerTopMinY = float.MaxValue;
            float cleavTopMaxProj = float.MinValue, cleavTopMinProj = float.MaxValue;
            float tipProj = Vector3.Dot(plugTipW - plugBaseW, plugAxisW);

            for (int f = 0; f < N; f++)
            {
                playable.SetTime(((30 + f) * dt) % clipLen);
                graph.Evaluate(0f);
                handRig.StepHandFit(dt);
                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                sb.StepSoftBody(dt);

                lTipY[f] = sb.breastTipLeft != null ? sb.breastTipLeft.position.y : 0f;
                rTipY[f] = sb.breastTipRight != null ? sb.breastTipRight.position.y : 0f;
                lHandPos[f] = lHand != null ? lHand.position : Vector3.zero;
                lElbPos[f] = lElb != null ? lElb.position : Vector3.zero;
                if (head != null)
                {
                    headZMin = Mathf.Min(headZMin, head.position.z);
                    headZMax = Mathf.Max(headZMax, head.position.z);
                }

                if (sb.breastTipLeft != null && sb.breastTipRight != null)
                {
                    float sep = Vector3.Distance(sb.breastTipLeft.position, sb.breastTipRight.position);
                    float minNonPen = sb.rigTuning.collisionRadius * 1.98f + (sb.rigTuning.breastsCowWeight / 100f) * 0.011f * (sb.breastLeft != null ? sb.breastLeft.localScale.x : 1f);
                    float overlapMm = (minNonPen - sep) * 1000f;
                    if (overlapMm > maxInterOverlapMm) maxInterOverlapMm = overlapMm;
                }

                if (f % 2 == 0 && breastVerts.Count > 0)
                {
                    bodySmr.BakeMesh(tmpMesh);
                    var verts = tmpMesh.vertices;
                    var l2w = bodySmr.transform.localToWorldMatrix;

                    // Measure highest breast inner-cleavage mound top (wide |x|<=5.5cm AND strict front-center |x|<=2.8cm!)
                    float frameTopY = float.MinValue;
                    float frameCenterTopY = float.MinValue;
                    float frameTopProj = float.MinValue;
                    for (int k = 0; k < breastVerts.Count; k++)
                    {
                        Vector3 wp = l2w.MultiplyPoint3x4(verts[breastVerts[k]]);
                        float dx = Mathf.Abs(wp.x - plugTipW.x);
                        if (dx <= 0.055f && wp.z >= plugTipW.z - 0.030f)
                        {
                            if (wp.y > frameTopY) frameTopY = wp.y;
                            float pr = Vector3.Dot(wp - plugBaseW, plugAxisW);
                            if (pr > frameTopProj) frameTopProj = pr;
                        }
                        if (dx <= 0.028f && wp.z >= plugTipW.z - 0.020f)
                        {
                            if (wp.y > frameCenterTopY) frameCenterTopY = wp.y;
                        }
                    }
                    if (frameTopY > -900f)
                    {
                        cleavTopMaxY = Mathf.Max(cleavTopMaxY, frameTopY);
                        cleavTopMinY = Mathf.Min(cleavTopMinY, frameTopY);
                    }
                    if (frameCenterTopY > -900f)
                    {
                        centerTopMaxY = Mathf.Max(centerTopMaxY, frameCenterTopY);
                        centerTopMinY = Mathf.Min(centerTopMinY, frameCenterTopY);
                    }
                    if (frameTopProj > -900f)
                    {
                        cleavTopMaxProj = Mathf.Max(cleavTopMaxProj, frameTopProj);
                        cleavTopMinProj = Mathf.Min(cleavTopMinProj, frameTopProj);
                    }

                    // Measure worst breast skin edge stretch strain (ignoring sub-5mm micro-seam edges)
                    for (int ei = 0; ei < restEdges.Count; ei++)
                    {
                        var ed = restEdges[ei];
                        if (ed.restLen < 0.005f) continue;
                        float curLen = Vector3.Distance(verts[ed.a], verts[ed.b]);
                        float stRatio = curLen / ed.restLen;
                        if (stRatio > maxStrain) maxStrain = stRatio;
                    }
                }
            }

            float lRangeCm = (lTipY.Max() - lTipY.Min()) * 100f;
            float rRangeCm = (rTipY.Max() - rTipY.Min()) * 100f;
            float lMean = lTipY.Average(), rMean = rTipY.Average();
            float cov = 0f, varL = 0f, varR = 0f;
            for (int f = 0; f < N; f++)
            {
                float dl = lTipY[f] - lMean, dr = rTipY[f] - rMean;
                cov += dl * dr; varL += dl * dl; varR += dr * dr;
            }
            float lrCorr = (varL > 1e-10f && varR > 1e-10f) ? cov / Mathf.Sqrt(varL * varR) : 0f;

            float maxElAcc = 0f, maxHdAcc = 0f, maxTipAcc = 0f;
            for (int f = 1; f < N - 1; f++)
            {
                maxElAcc = Mathf.Max(maxElAcc, (lElbPos[f + 1] - 2f * lElbPos[f] + lElbPos[f - 1]).magnitude * 1000f);
                maxHdAcc = Mathf.Max(maxHdAcc, (lHandPos[f + 1] - 2f * lHandPos[f] + lHandPos[f - 1]).magnitude * 1000f);
                maxTipAcc = Mathf.Max(maxTipAcc, Mathf.Abs(lTipY[f + 1] - 2f * lTipY[f] + lTipY[f - 1]) * 1000f);
            }

            bodySmr.forceMatrixRecalculationPerRender = prevRecalc;
            UnityEngine.Object.DestroyImmediate(tmpMesh);
            graph.Destroy();

            float headZCm = (headZMax - headZMin) * 100f;
            float tipVsTopPeakYCm = (plugTipW.y - cleavTopMaxY) * 100f;
            float tipVsCenterPeakCm = (plugTipW.y - centerTopMaxY) * 100f;
            float tipVsTopLowYCm  = (plugTipW.y - cleavTopMinY) * 100f;
            float tipVsTopPeakAxCm = (tipProj - cleavTopMaxProj) * 100f;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "VMD_DERIVED_DIAG[{0} {1}]: LTipY={2:F2}cm RTipY={3:F2}cm LR_Corr={4:+0.00;-0.00} TipVsTopY(Peak={5:+0.0;-0.0},Ctr={6:+0.0;-0.0},Low={7:+0.0;-0.0}cm) TipVsAx={8:+0.0;-0.0}cm Strain={9:F2}x HeadZ={10:F2}cm MaxAcc(El={11:F1},Hand={12:F1},TipY={13:F1}mm)",
                go.name, label, lRangeCm, rRangeCm, lrCorr, tipVsTopPeakYCm, tipVsCenterPeakCm, tipVsTopLowYCm, tipVsTopPeakAxCm, maxStrain, headZCm, maxElAcc, maxHdAcc, maxTipAcc));

            return string.Format(CultureInfo.InvariantCulture,
                "{{\"variant\":\"{0}\",\"clip\":\"{1}\",\"l_tip_y_cm\":{2:F2},\"r_tip_y_cm\":{3:F2},\"lr_corr\":{4:F2},\"tip_vs_top_peak_cm\":{5:F2},\"tip_vs_center_cm\":{6:F2},\"strain\":{7:F2},\"head_z_cm\":{8:F2},\"max_tip_acc_mm\":{9:F2}}}",
                go.name, label, lRangeCm, rRangeCm, lrCorr, tipVsTopPeakYCm, tipVsCenterPeakCm, maxStrain, headZCm, maxTipAcc);
        }

        private static float GetMean(Dictionary<string, float> map, string key, float fallback)
        {
            return map.TryGetValue(key, out float v) ? v : fallback;
        }

        private static string GetArg(string[] args, string name, string defaultValue)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return defaultValue;
        }
    }
}
