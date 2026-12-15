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

        /// <summary>
        /// Reusable batchmode entry point for general VMD clips whose MMD 下半身 (Hips) rotates strongly
        /// independently of 上半身 (Spine): extracts TRUE world-space torso pitch (Hips->Chest) + Chest + Neck + Head +
        /// Arms/Hands/Fingers from [startFrame..endFrame], solves Spine Front-Back in closed loop onto a fixed
        /// symmetrized Kneel or Seiza lower body (Hips-Lock + Auto-Flat-Shin + Knee-Lock + FootIK sync), and runs
        /// full 3-variant closed-loop breast/hand/GPZ-Normal-socket diagnostics across the complete clip cycle.
        /// </summary>
        public static void DeriveVmdWorldUpperOnFixedLowerBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string vmdClipPath     = GetArg(args, "-vmdClip", "Assets/GameCharacters/Common/Motions/VMD_Girl/VMD_Girl_001.anim");
                string refLowerPath    = GetArg(args, "-refLowerClip", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_001.anim");
                string outputFolder    = GetArg(args, "-outputFolder", "Assets/GameCharacters/Common/Motions/VMD_Girl_Derived");
                string clipName        = GetArg(args, "-clipName", "VMD_Seiza_Girl01");
                string scenePath       = GetArg(args, "-motionScene", "Assets/Scenes/MilltinaMotionTest.unity");
                int startFrame         = int.Parse(GetArg(args, "-startFrame", "1235"), CultureInfo.InvariantCulture);
                int endFrame           = int.Parse(GetArg(args, "-endFrame", "1350"), CultureInfo.InvariantCulture);
                int fps                = int.Parse(GetArg(args, "-fps", "30"), CultureInfo.InvariantCulture);
                string basePitchArg    = GetArg(args, "-spineBasePitchDeg", "NaN");
                float spineBasePitch   = string.Equals(basePitchArg, "NaN", StringComparison.OrdinalIgnoreCase)
                    ? float.NaN
                    : float.Parse(basePitchArg, CultureInfo.InvariantCulture);
                float spineMotionScale = float.Parse(GetArg(args, "-spineMotionScale", "1.0"), CultureInfo.InvariantCulture);
                float chestMotionScale = float.Parse(GetArg(args, "-chestMotionScale", "1.0"), CultureInfo.InvariantCulture);
                float chestBias        = float.Parse(GetArg(args, "-chestBias", "0.0"), CultureInfo.InvariantCulture);
                float headMotionScale  = float.Parse(GetArg(args, "-headMotionScale", "1.0"), CultureInfo.InvariantCulture);
                float headNodBias      = float.Parse(GetArg(args, "-headNodBias", "0.0"), CultureInfo.InvariantCulture);
                float armStrokeGain    = float.Parse(GetArg(args, "-armStrokeGain", "1.0"), CultureInfo.InvariantCulture);
                float upwardShPump     = float.Parse(GetArg(args, "-upwardShPump", "0.0"), CultureInfo.InvariantCulture);
                float upwardArmPump    = float.Parse(GetArg(args, "-upwardArmPump", "0.0"), CultureInfo.InvariantCulture);
                float seizaBounceLeg   = float.Parse(GetArg(args, "-seizaBounceLegStretch", "0.0"), CultureInfo.InvariantCulture);
                bool symmetrizeArms    = !string.Equals(GetArg(args, "-symmetrizeArms", "false"), "false", StringComparison.OrdinalIgnoreCase);
                bool copyRightFingers  = string.Equals(GetArg(args, "-copyRightFingersToLeft", "false"), "true", StringComparison.OrdinalIgnoreCase);
                int armSmoothPasses    = int.Parse(GetArg(args, "-armSmoothPasses", "0"), CultureInfo.InvariantCulture);
                float liftFollowGain   = float.Parse(GetArg(args, "-liftFollowGain", "1.15"), CultureInfo.InvariantCulture);
                float underLiftM       = float.Parse(GetArg(args, "-underLiftMeters", "0.011"), CultureInfo.InvariantCulture);
                float squeezeStrength  = float.Parse(GetArg(args, "-squeezeStrength", "0.70"), CultureInfo.InvariantCulture);
                string contactModeArg  = GetArg(args, "-contactMode", "BreastSurfaceSocketIK");
                HandContactMode cMode  = string.Equals(contactModeArg, "ForearmCradleHug", StringComparison.OrdinalIgnoreCase)
                    ? HandContactMode.ForearmCradleHug
                    : string.Equals(contactModeArg, "LateralArmSqueeze", StringComparison.OrdinalIgnoreCase)
                        ? HandContactMode.LateralArmSqueeze
                        : string.Equals(contactModeArg, "OpenLoopOffsetAndAngles", StringComparison.OrdinalIgnoreCase)
                            ? HandContactMode.OpenLoopOffsetAndAngles
                            : HandContactMode.BreastSurfaceSocketIK;
                bool isSeiza           = !string.Equals(GetArg(args, "-isSeiza", clipName.IndexOf("Seiza", StringComparison.OrdinalIgnoreCase) >= 0 ? "true" : "false"), "false", StringComparison.OrdinalIgnoreCase);
                bool handsBehindHead   = string.Equals(GetArg(args, "-handsBehindHead", "false"), "true", StringComparison.OrdinalIgnoreCase);
                bool keepUpperLateral  = string.Equals(GetArg(args, "-keepUpperLateral", "false"), "true", StringComparison.OrdinalIgnoreCase);
                bool skipBreastDiag    = string.Equals(GetArg(args, "-skipBreastDiag", handsBehindHead ? "true" : "false"), "true", StringComparison.OrdinalIgnoreCase);
                bool diagnoseOnly      = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string extBreastGrab   = GetArg(args, "-externalBreastGrab", "none");
                float extLiftMeters    = float.Parse(GetArg(args, "-extLiftMeters", "-1"), CultureInfo.InvariantCulture);
                float extPitchDeg      = float.Parse(GetArg(args, "-extPitchDeg", "-1"), CultureInfo.InvariantCulture);
                float extLatSqueeze    = float.Parse(GetArg(args, "-extLatSqueeze", "-1"), CultureInfo.InvariantCulture);
                float extInwardGather  = float.Parse(GetArg(args, "-extInwardGather", "-1"), CultureInfo.InvariantCulture);
                float extInwardYaw     = float.Parse(GetArg(args, "-extInwardYaw", "-1"), CultureInfo.InvariantCulture);
                bool extFingerDimples  = !string.Equals(GetArg(args, "-extFingerDimples", "true"), "false", StringComparison.OrdinalIgnoreCase);
                bool showExternalHands = string.Equals(GetArg(args, "-showExternalHands", "true"), "true", StringComparison.OrdinalIgnoreCase);
                string extHandsPrefab  = GetArg(args, "-externalHandsPrefab", "Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts.prefab");
                float extBackDepthM    = float.Parse(GetArg(args, "-extBackDepthMeters", "0.006"), CultureInfo.InvariantCulture);
                float extHandScale     = float.Parse(GetArg(args, "-extHandScale", "0.0"), CultureInfo.InvariantCulture);
                float oppSpreadM       = float.Parse(GetArg(args, "-oppSpreadMeters", "0.013"), CultureInfo.InvariantCulture);
                float oppSpreadYawDeg  = float.Parse(GetArg(args, "-oppSpreadYawDeg", "19.0"), CultureInfo.InvariantCulture);
                string nipplePlugArg   = GetArg(args, "-nipplePlug", "none");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                EnsureAssetFolder(outputFolder);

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

                string outClipPath = $"{outputFolder.TrimEnd('/')}/{clipName}.anim";
                AnimationClip outClip;
                if (diagnoseOnly)
                {
                    outClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(outClipPath);
                    if (outClip == null)
                        throw new FileNotFoundException($"Missing target clip for -diagnoseOnly: {outClipPath}");
                }
                else
                {
                    var vmdClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(vmdClipPath);
                    var refLowerClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(refLowerPath);
                    if (vmdClip == null || refLowerClip == null)
                        throw new FileNotFoundException($"Missing clip(s): vmdClip={vmdClip != null} ({vmdClipPath}), refLowerClip={refLowerClip != null} ({refLowerPath})");

                    outClip = BuildVmdWorldUpperFixedLowerClip(
                        cowAnim, cowBodySmr,
                        vmdClip, refLowerClip,
                        clipName, outClipPath,
                        startFrame, endFrame, fps,
                        spineBasePitch, spineMotionScale,
                        chestMotionScale, chestBias,
                        headMotionScale, headNodBias,
                        armStrokeGain, upwardShPump, upwardArmPump, symmetrizeArms, seizaBounceLeg, copyRightFingers, armSmoothPasses,
                        handsBehindHead, keepUpperLateral);

                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }

                var diagSummaries = new List<string>();
                bool runExtGrabDiag = string.Equals(extBreastGrab, "right", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(extBreastGrab, "left", StringComparison.OrdinalIgnoreCase);
                if (runExtGrabDiag)
                {
                    bool extIsLeft = string.Equals(extBreastGrab, "left", StringComparison.OrdinalIgnoreCase);
                    var hold = ExternalBreastHoldParams.CreateTwoHandLiftDefault(1.0f);
                    if (extLiftMeters >= 0f) hold.liftMeters = extLiftMeters;
                    if (extPitchDeg >= 0f) hold.pitchUpDeg = extPitchDeg;
                    if (extLatSqueeze >= 0f) hold.lateralSqueeze = extLatSqueeze;
                    if (extInwardGather >= 0f) hold.inwardGatherMeters = extInwardGather;
                    if (extInwardYaw >= 0f) hold.inwardYawDeg = extInwardYaw;

                    GameObject handsPrefabAsset = showExternalHands ? AssetDatabase.LoadAssetAtPath<GameObject>(extHandsPrefab) : null;
                    for (int vi = 0; vi < harness.variantInstances.Length; vi++)
                    {
                        harness.SelectVariant(vi);
                        GameObject vGo = harness.variantInstances[vi];
                        if (vGo == null) continue;
                        string s = RunExternalBreastGrabDiagnostic(
                            vGo, outClip, clipName, extIsLeft, hold, extFingerDimples,
                            handsPrefabAsset, extBackDepthM, extHandScale, oppSpreadM, oppSpreadYawDeg, nipplePlugArg);
                        diagSummaries.Add(s);
                    }
                }
                else if (!skipBreastDiag)
                {
                    for (int vi = 0; vi < harness.variantInstances.Length; vi++)
                    {
                        harness.SelectVariant(vi);
                        GameObject vGo = harness.variantInstances[vi];
                        if (vGo == null) continue;
                        string s = RunVmdDerivedFullInteractionDiagnostic(vGo, outClip, clipName, isSeiza, liftFollowGain, underLiftM, squeezeStrength, cMode);
                        diagSummaries.Add(s);
                    }
                }

                string json = "{"
                    + $"\"output_folder\":\"{outputFolder}\","
                    + $"\"clip_path\":\"{outClipPath}\","
                    + $"\"clip_name\":\"{clipName}\","
                    + $"\"start_frame\":{startFrame},"
                    + $"\"end_frame\":{endFrame},"
                    + $"\"duration_sec\":{outClip.length.ToString("F3", CultureInfo.InvariantCulture)},"
                    + $"\"lift_follow_gain\":{liftFollowGain.ToString("F2", CultureInfo.InvariantCulture)},"
                    + $"\"under_lift_m\":{underLiftM.ToString("F3", CultureInfo.InvariantCulture)},"
                    + $"\"diagnostics\":[{string.Join(",", diagSummaries)}]"
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("VMD_WORLD_DERIVE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private static AnimationClip BuildVmdWorldUpperFixedLowerClip(
            Animator animator,
            SkinnedMeshRenderer bodySmr,
            AnimationClip vmdClip,
            AnimationClip refLowerClip,
            string newName,
            string outAssetPath,
            int startFrame,
            int endFrame,
            int fps,
            float spineBasePitchDeg,
            float spineMotionScale,
            float chestMotionScale,
            float chestBias,
            float headMotionScale,
            float headNodBias,
            float armStrokeGain,
            float upwardShoulderPump,
            float upwardArmPump,
            bool symmetrizeArms = false,
            float seizaBounceLegStretch = 0.0f,
            bool copyRightFingersToLeft = false,
            int armSmoothPasses = 0,
            bool handsBehindHead = false,
            bool keepUpperLateral = false)
        {
            int numFrames = Mathf.Max(2, endFrame - startFrame);
            float dt = 1f / fps;
            float[] sampleTimes = new float[numFrames + 1];
            for (int i = 0; i <= numFrames; i++) sampleTimes[i] = i * dt;

            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            Transform lLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform rLower = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            Transform lFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);

            // 1. Sample TRUE world-space Spine forward lean (Spine -> Chest, strictly independent of Hips/下半身!) from vmdClip
            Transform spineOrigin = spine != null ? spine : hips;
            float[] vmdTorsoLeanDeg = new float[numFrames + 1];
            float vmdChestMin = 999f, vmdChestMax = -999f, vmdHeadMin = 999f, vmdHeadMax = -999f;
            {
                var gM = PlayableGraph.Create("VmdMeasureWorldUpper"); gM.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var oM = AnimationPlayableOutput.Create(gM, "Anim", animator);
                var pM = AnimationClipPlayable.Create(gM, vmdClip); pM.SetApplyFootIK(false); pM.SetApplyPlayableIK(false);
                oM.SetSourcePlayable(pM); gM.Play();
                for (int i = 0; i <= numFrames; i++)
                {
                    float vt = (startFrame + i) / Mathf.Max(1f, vmdClip.frameRate);
                    pM.SetTime(vt); gM.Evaluate(0f);
                    Vector3 spineSeg = (chest.position - spineOrigin.position).normalized;
                    vmdTorsoLeanDeg[i] = Mathf.Atan2(spineSeg.z, Mathf.Max(1e-4f, spineSeg.y)) * Mathf.Rad2Deg;
                    float chPitch = Mathf.Atan2(chest.up.z, Mathf.Max(1e-4f, chest.up.y)) * Mathf.Rad2Deg;
                    vmdChestMin = Mathf.Min(vmdChestMin, chPitch); vmdChestMax = Mathf.Max(vmdChestMax, chPitch);
                    if (head != null)
                    {
                        float hEl = Mathf.Asin(Mathf.Clamp(head.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                        vmdHeadMin = Mathf.Min(vmdHeadMin, hEl); vmdHeadMax = Mathf.Max(vmdHeadMax, hEl);
                    }
                }
                gM.Destroy();
            }

            // Seam-blend tail 4 frames + 1-pass gentle periodic binomial smoothing to soften sharp 5f VMD keyframe corners
            {
                float dEnd = vmdTorsoLeanDeg[0] - vmdTorsoLeanDeg[numFrames];
                int bl = Mathf.Min(5, numFrames / 4);
                for (int k = 0; k <= bl; k++)
                {
                    int idx = numFrames - bl + k;
                    float w = 0.5f - 0.5f * Mathf.Cos(Mathf.PI * k / bl);
                    vmdTorsoLeanDeg[idx] += dEnd * w;
                }
                vmdTorsoLeanDeg[numFrames] = vmdTorsoLeanDeg[0];

                float[] sm = new float[numFrames + 1];
                for (int i = 0; i < numFrames; i++)
                    sm[i] = 0.25f * vmdTorsoLeanDeg[(i - 1 + numFrames) % numFrames]
                          + 0.50f * vmdTorsoLeanDeg[i]
                          + 0.25f * vmdTorsoLeanDeg[(i + 1) % numFrames];
                sm[numFrames] = sm[0];
                vmdTorsoLeanDeg = sm;
            }
            float vmdTorsoMean = 0f;
            for (int i = 0; i < numFrames; i++) vmdTorsoMean += vmdTorsoLeanDeg[i];
            vmdTorsoMean /= numFrames;

            float baseLean = float.IsNaN(spineBasePitchDeg) ? vmdTorsoMean : spineBasePitchDeg;
            float[] targetTorsoLeanDeg = new float[numFrames + 1];
            for (int i = 0; i <= numFrames; i++)
                targetTorsoLeanDeg[i] = baseLean + (vmdTorsoLeanDeg[i] - vmdTorsoMean) * spineMotionScale;
            targetTorsoLeanDeg[numFrames] = targetTorsoLeanDeg[0];

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "VMD_WORLD_UPPER_MEASURED[{0}]: VmdTorsoLean=[{1:F1}..{2:F1}]deg (avg={3:F1}) -> Target=[{4:F1}..{5:F1}]deg | VmdChestUpPitch=[{6:F1}..{7:F1}]deg VmdHeadEl=[{8:F1}..{9:F1}]deg",
                newName, vmdTorsoLeanDeg.Min(), vmdTorsoLeanDeg.Max(), vmdTorsoMean,
                targetTorsoLeanDeg.Min(), targetTorsoLeanDeg.Max(), vmdChestMin, vmdChestMax, vmdHeadMin, vmdHeadMax));

            // 2. Collect reference Seiza/Kneel lower-body curves and VMD upper-body curves
            var refCurveMap = new Dictionary<string, AnimationCurve>();
            var refMeans = new Dictionary<string, float>();
            foreach (var b in AnimationUtility.GetCurveBindings(refLowerClip))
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

            var vmdCurveMap = new Dictionary<string, AnimationCurve>();
            foreach (var b in AnimationUtility.GetCurveBindings(vmdClip))
            {
                if (b.type != typeof(Animator) || !string.IsNullOrEmpty(b.path)) continue;
                var c = AnimationUtility.GetEditorCurve(vmdClip, b);
                if (c != null) vmdCurveMap[b.propertyName] = c;
            }

            // Capture reference clip's average Hips pitch and t=0 FootIK baseline
            Quaternion origLFootWorld = Quaternion.identity, origRFootWorld = Quaternion.identity;
            Quaternion origBodyRot = Quaternion.identity;
            Quaternion origLGoalQ = Quaternion.identity, origRGoalQ = Quaternion.identity;
            float avgHipsPitchDeg = 0f;
            {
                var gR = PlayableGraph.Create("RefLowerSample"); gR.SetTimeUpdateMode(DirectorUpdateMode.Manual);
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

            var clip = new AnimationClip { name = newName, frameRate = fps };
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

            float[] SampleVmdSeamless(AnimationCurve c, float gainAroundMean, float bias = 0f, bool clampUnit = false)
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

                float deltaEnd = raw[0] - raw[numFrames];
                int blendLen = Mathf.Min(5, numFrames / 4);
                for (int k = 0; k <= blendLen; k++)
                {
                    int idx = numFrames - blendLen + k;
                    float w = 0.5f - 0.5f * Mathf.Cos(Mathf.PI * k / blendLen);
                    raw[idx] += deltaEnd * w;
                }
                raw[numFrames] = raw[0];

                for (int i = 0; i <= numFrames; i++)
                {
                    float v = mean + (raw[i] - mean) * gainAroundMean + bias;
                    if (clampUnit) v = Mathf.Clamp(v, -1.0f, 1.0f);
                    raw[i] = v;
                }
                raw[numFrames] = raw[0];
                return raw;
            }

            float symUL_FB = 0.5f * (GetMean(refMeans, "Left Upper Leg Front-Back", -0.417f) + GetMean(refMeans, "Right Upper Leg Front-Back", -0.417f));
            float symUL_IO = 0.5f * (Mathf.Abs(GetMean(refMeans, "Left Upper Leg In-Out", -0.040f)) + Mathf.Abs(GetMean(refMeans, "Right Upper Leg In-Out", 0.040f)));
            float symUL_Tw = 0.5f * (Mathf.Abs(GetMean(refMeans, "Left Upper Leg Twist In-Out", 0.030f)) + Mathf.Abs(GetMean(refMeans, "Right Upper Leg Twist In-Out", -0.030f)));
            float symLL_St = 0.5f * (GetMean(refMeans, "Left Lower Leg Stretch", -0.850f) + GetMean(refMeans, "Right Lower Leg Stretch", -0.850f));
            float symFt_UD = 0.5f * (GetMean(refMeans, "Left Foot Up-Down", 0.940f) + GetMean(refMeans, "Right Foot Up-Down", 0.940f));
            float symFt_Tw = 0.5f * (Mathf.Abs(GetMean(refMeans, "Left Foot Twist In-Out", 0.020f)) + Mathf.Abs(GetMean(refMeans, "Right Foot Twist In-Out", -0.020f)));
            float symTo_UD = 0.5f * (GetMean(refMeans, "Left Toes Up-Down", 0.150f) + GetMean(refMeans, "Right Toes Up-Down", 0.150f));
            float seedSpineFB = GetMean(refMeans, "Spine Front-Back", -0.35f);

            foreach (string prop in allProps)
            {
                if (int.TryParse(prop, out _)) continue;
                var binding = EditorCurveBinding.FloatCurve("", typeof(Animator), prop);
                var keys = new Keyframe[numFrames + 1];

                if (IsArmOrHandProp(prop) && vmdCurveMap.TryGetValue(prop, out var cArm))
                {
                    bool isFinger = prop.StartsWith("LeftHand.", StringComparison.Ordinal) || prop.StartsWith("RightHand.", StringComparison.Ordinal);
                    AnimationCurve srcArm = cArm;
                    if (copyRightFingersToLeft && prop.StartsWith("LeftHand.", StringComparison.Ordinal))
                    {
                        string rProp = "RightHand." + prop.Substring("LeftHand.".Length);
                        if (vmdCurveMap.TryGetValue(rProp, out var cRFing)) srcArm = cRFing;
                    }
                    float gain = isFinger ? 1.0f : armStrokeGain;
                    bool clampU = !isFinger && Mathf.Abs(gain - 1.0f) > 1e-4f;
                    float[] vals = SampleVmdSeamless(srcArm, gain, 0f, clampU);
                    if (symmetrizeArms && !isFinger)
                    {
                        string mirrorProp = prop.StartsWith("Left ", StringComparison.Ordinal)
                            ? "Right " + prop.Substring(5)
                            : (prop.StartsWith("Right ", StringComparison.Ordinal) ? "Left " + prop.Substring(6) : null);
                        if (!string.IsNullOrEmpty(mirrorProp) && vmdCurveMap.TryGetValue(mirrorProp, out var cMir))
                        {
                            float[] mVals = SampleVmdSeamless(cMir, gain, 0f, clampU);
                            for (int i = 0; i <= numFrames; i++) vals[i] = 0.5f * (vals[i] + mVals[i]);
                        }
                    }
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], vals[i]);
                }
                else if (prop == "Chest Front-Back" && vmdCurveMap.TryGetValue(prop, out var cChest))
                {
                    float[] vals = SampleVmdSeamless(cChest, chestMotionScale, chestBias, true);
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], vals[i]);
                }
                else if (prop == "Neck Nod Down-Up" && vmdCurveMap.TryGetValue(prop, out var cNeck))
                {
                    float[] vals = SampleVmdSeamless(cNeck, headMotionScale, 0f, true);
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], vals[i]);
                }
                else if (prop == "Head Nod Down-Up" && vmdCurveMap.TryGetValue(prop, out var cHead))
                {
                    float[] vals = SampleVmdSeamless(cHead, headMotionScale, headNodBias, true);
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], vals[i]);
                }
                else if ((prop == "Neck Tilt Left-Right" || prop == "Neck Turn Left-Right" ||
                          prop == "Head Tilt Left-Right" || prop == "Head Turn Left-Right") &&
                         vmdCurveMap.TryGetValue(prop, out var cHeadLat))
                {
                    float[] vals = SampleVmdSeamless(cHeadLat, headMotionScale * 0.5f, 0f, true);
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], vals[i]);
                }
                else if (prop == "Spine Front-Back")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], seedSpineFB);
                }
                else if (prop == "Spine Left-Right" || prop == "Spine Twist Left-Right" ||
                         prop == "Chest Left-Right" || prop == "Chest Twist Left-Right")
                {
                    if (keepUpperLateral && vmdCurveMap.TryGetValue(prop, out var cLat))
                    {
                        float[] vals = SampleVmdSeamless(cLat, 0.70f, 0f, false);
                        float dc = 0f;
                        for (int i = 0; i < numFrames; i++) dc += vals[i];
                        dc /= numFrames;
                        for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], Mathf.Clamp(vals[i] - dc, -0.60f, 0.60f));
                    }
                    else
                    {
                        for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], 0f);
                    }
                }
                else if (prop == "UpperChest Front-Back" || prop == "UpperChest Left-Right" || prop == "UpperChest Twist Left-Right" ||
                         prop == "Left Lower Leg Twist In-Out" || prop == "Right Lower Leg Twist In-Out")
                {
                    for (int i = 0; i <= numFrames; i++) keys[i] = new Keyframe(sampleTimes[i], 0f);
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

            var preSettings = AnimationUtility.GetAnimationClipSettings(clip);
            preSettings.loopTime = true;
            preSettings.loopBlend = false;
            preSettings.loopBlendOrientation = true;
            preSettings.loopBlendPositionY = true;
            preSettings.loopBlendPositionXZ = true;
            preSettings.keepOriginalOrientation = true;
            preSettings.keepOriginalPositionY = true;
            preSettings.keepOriginalPositionXZ = true;
            AnimationUtility.SetAnimationClipSettings(clip, preSettings);

            // 3. Interleaved Closed-Loop Solver: Hips-Lock + Auto-Flat-Shin + Exact World Spine Pitch Match!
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
            var bSpFB   = EditorCurveBinding.FloatCurve("", typeof(Animator), "Spine Front-Back");

            Quaternion targetHipsRot = Quaternion.Euler(avgHipsPitchDeg, 0f, 0f);
            var newBodyRotAtTime = new Quaternion[sampleTimes.Length];
            var tmpBake = new Mesh();

            void LockHipsPass(int iters)
            {
                for (int iter = 0; iter < iters; iter++)
                {
                    var cRQx = AnimationUtility.GetEditorCurve(clip, bRootQx);
                    var cRQy = AnimationUtility.GetEditorCurve(clip, bRootQy);
                    var cRQz = AnimationUtility.GetEditorCurve(clip, bRootQz);
                    var cRQw = AnimationUtility.GetEditorCurve(clip, bRootQw);
                    var kRQx = new Keyframe[sampleTimes.Length]; var kRQy = new Keyframe[sampleTimes.Length];
                    var kRQz = new Keyframe[sampleTimes.Length]; var kRQw = new Keyframe[sampleTimes.Length];

                    var gH = PlayableGraph.Create("VmdWorldLockHips"); gH.SetTimeUpdateMode(DirectorUpdateMode.Manual);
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

                    kRQx[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kRQx[0].value);
                    kRQy[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kRQy[0].value);
                    kRQz[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kRQz[0].value);
                    kRQw[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kRQw[0].value);
                    newBodyRotAtTime[sampleTimes.Length - 1] = newBodyRotAtTime[0];
                    SetSmoothCurve(clip, bRootQx, kRQx); SetSmoothCurve(clip, bRootQy, kRQy);
                    SetSmoothCurve(clip, bRootQz, kRQz); SetSmoothCurve(clip, bRootQw, kRQw);
                }
            }

            // Pass A1: Lock Hips + auto-level shins dead-flat on floor
            float curUL_FB = symUL_FB;
            for (int pass = 0; pass < 3; pass++)
            {
                LockHipsPass(2);
                if (pass < 2 && lFoot != null && lLower != null)
                {
                    var gS = PlayableGraph.Create("VmdWorldLevelShin"); gS.SetTimeUpdateMode(DirectorUpdateMode.Manual);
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

            // Pass A2: Closed-loop Spine Front-Back match to targetTorsoLeanDeg[i] (re-locking Hips each step!)
            float maxSpineErrDeg = 0f;
            for (int iter = 0; iter < 4; iter++)
            {
                var cSp = AnimationUtility.GetEditorCurve(clip, bSpFB);
                var kSp = new Keyframe[sampleTimes.Length];
                var gSp = PlayableGraph.Create("VmdWorldSpineSolve"); gSp.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var oSp = AnimationPlayableOutput.Create(gSp, "Anim", animator);
                var pSp = AnimationClipPlayable.Create(gSp, clip); pSp.SetApplyFootIK(false); pSp.SetApplyPlayableIK(false);
                oSp.SetSourcePlayable(pSp); gSp.Play();

                maxSpineErrDeg = 0f;
                for (int i = 0; i < sampleTimes.Length; i++)
                {
                    float t = sampleTimes[i]; pSp.SetTime(t); gSp.Evaluate(0f);
                    Vector3 spineSeg = (chest.position - spineOrigin.position).normalized;
                    float curLean = Mathf.Atan2(spineSeg.z, Mathf.Max(1e-4f, spineSeg.y)) * Mathf.Rad2Deg;
                    float err = targetTorsoLeanDeg[i] - curLean;
                    maxSpineErrDeg = Mathf.Max(maxSpineErrDeg, Mathf.Abs(err));
                    // Negative Spine Front-Back bends forward (+lean), positive bends backward (-lean)
                    float nextV = Mathf.Clamp(cSp.Evaluate(t) - err / 40f * 0.80f, -0.95f, 0.95f);
                    kSp[i] = new Keyframe(t, nextV);
                }
                gSp.Destroy();
                kSp[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kSp[0].value);
                SetSmoothCurve(clip, bSpFB, kSp);
                LockHipsPass(2);
            }

            // Optional in-phase shoulder/arm upward lift AND Seiza knee-hinge vertical bounce (matching PZ1_Seiza_003!)
            // synced to original VMD vertical bounce (RootT.y) when present, or solved chest trajectory otherwise!
            if (upwardShoulderPump > 1e-4f || upwardArmPump > 1e-4f || seizaBounceLegStretch > 1e-4f)
            {
                float[] phaseSignal = new float[numFrames + 1];
                bool usedVmdRootY = false;
                if (vmdCurveMap.TryGetValue("RootT.y", out var cVmdRy))
                {
                    float[] ry = SampleVmdSeamless(cVmdRy, 1.0f, 0f, false);
                    float rySpan = ry.Max() - ry.Min();
                    if (rySpan >= 0.015f)
                    {
                        phaseSignal = ry;
                        usedVmdRootY = true;
                    }
                }
                if (!usedVmdRootY)
                {
                    var gPh = PlayableGraph.Create("VmdWorldBreastPhase"); gPh.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var oPh = AnimationPlayableOutput.Create(gPh, "Anim", animator);
                    var pPh = AnimationClipPlayable.Create(gPh, clip); pPh.SetApplyFootIK(false); pPh.SetApplyPlayableIK(false);
                    oPh.SetSourcePlayable(pPh); gPh.Play();
                    for (int i = 0; i <= numFrames; i++)
                    {
                        pPh.SetTime(sampleTimes[i]); gPh.Evaluate(0f);
                        phaseSignal[i] = chest.position.y + chest.forward.y * 0.14f;
                    }
                    gPh.Destroy();
                }

                float lo = phaseSignal.Min(), hi = phaseSignal.Max();
                float mid = 0.5f * (lo + hi);
                float half = Mathf.Max(1e-5f, 0.5f * (hi - lo));
                float[] norm = new float[numFrames];
                for (int i = 0; i < numFrames; i++) norm[i] = Mathf.Clamp((phaseSignal[i] - mid) / half, -1f, 1f);
                int smPasses = usedVmdRootY ? (armSmoothPasses > 0 ? 4 : 1) : 3;
                for (int pass = 0; pass < smPasses; pass++)
                {
                    float[] next = new float[numFrames];
                    for (int i = 0; i < numFrames; i++)
                        next[i] = 0.25f * norm[(i - 1 + numFrames) % numFrames] + 0.50f * norm[i] + 0.25f * norm[(i + 1) % numFrames];
                    norm = next;
                }
                float maxA = Mathf.Max(1e-4f, norm.Max(v => Mathf.Abs(v)));
                float[] uWave = new float[numFrames + 1];
                for (int i = 0; i < numFrames; i++) uWave[i] = norm[i] / maxA;
                uWave[numFrames] = uWave[0];

                void AddPump(string propName, float amp, float dcBias, float loC, float hiC)
                {
                    if (Mathf.Abs(amp) < 1e-5f) return;
                    var b = EditorCurveBinding.FloatCurve("", typeof(Animator), propName);
                    var c = AnimationUtility.GetEditorCurve(clip, b);
                    if (c == null) return;
                    var ks = new Keyframe[numFrames + 1];
                    for (int i = 0; i <= numFrames; i++)
                        ks[i] = new Keyframe(sampleTimes[i], Mathf.Clamp(c.Evaluate(sampleTimes[i]) + amp * (uWave[i] + dcBias), loC, hiC));
                    ks[numFrames] = new Keyframe(sampleTimes[numFrames], ks[0].value);
                    SetSmoothCurve(clip, b, ks);
                }
                AddPump("Left Shoulder Down-Up",  upwardShoulderPump, 0.30f, -0.45f, 0.85f);
                AddPump("Right Shoulder Down-Up", upwardShoulderPump, 0.30f, -0.45f, 0.85f);
                AddPump("Left Arm Down-Up",       upwardArmPump,      0.25f, -0.95f, 0.60f);
                AddPump("Right Arm Down-Up",      upwardArmPump,      0.25f, -0.95f, 0.60f);
                AddPump("Left Forearm Stretch",  -upwardArmPump * 0.55f, 0.20f, -0.95f, 0.20f);
                AddPump("Right Forearm Stretch", -upwardArmPump * 0.55f, 0.20f, -0.95f, 0.20f);

                // Optional Seiza vertical hip-bounce off heels (identical kinematics to approved PZ1_Seiza_003!):
                //   - Hinges cleanly at the FIXED knee joint (KneeDrift == 0.00mm, ShinEl == 0.00deg on EVERY frame!)
                //   - Lifts Hips + Chest + Breasts smoothly straight UP at peak (rise01 = 1) so the plug tip hides cleanly
                //     inside the upper cleavage without over-stretching breast skin (Strain <= 1.25x)!
                if (seizaBounceLegStretch > 1e-4f)
                {
                    var bLLL_St = EditorCurveBinding.FloatCurve("", typeof(Animator), "Left Lower Leg Stretch");
                    var bRLL_St = EditorCurveBinding.FloatCurve("", typeof(Animator), "Right Lower Leg Stretch");
                    var kLL = new Keyframe[sampleTimes.Length];
                    bool isKneelBase = symLL_St > -0.55f;
                    for (int i = 0; i < sampleTimes.Length; i++)
                    {
                        float rise01 = 0.5f * (uWave[i] + 1f);
                        float llVal = isKneelBase
                            ? Mathf.Clamp(symLL_St - seizaBounceLegStretch * (1f - rise01), -0.92f, -0.25f)
                            : Mathf.Clamp(symLL_St + seizaBounceLegStretch * rise01, -0.95f, -0.45f);
                        kLL[i] = new Keyframe(sampleTimes[i], llVal);
                    }
                    kLL[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kLL[0].value);
                    SetSmoothCurve(clip, bLLL_St, kLL);
                    SetSmoothCurve(clip, bRLL_St, kLL);

                    // Per-frame closed-loop flat-shin solver: adjusts Upper Leg Front-Back[i] so shins remain 0.00deg flat on floor on EVERY frame!
                    for (int sPass = 0; sPass < 4; sPass++)
                    {
                        LockHipsPass(2);
                        var cUL = AnimationUtility.GetEditorCurve(clip, bLUL_FB);
                        var kUL = new Keyframe[sampleTimes.Length];
                        var gSF = PlayableGraph.Create("VmdWorldFlatShinBounce"); gSF.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var oSF = AnimationPlayableOutput.Create(gSF, "Anim", animator);
                        var pSF = AnimationClipPlayable.Create(gSF, clip); pSF.SetApplyFootIK(false); pSF.SetApplyPlayableIK(false);
                        oSF.SetSourcePlayable(pSF); gSF.Play();
                        for (int i = 0; i < sampleTimes.Length; i++)
                        {
                            float t = sampleTimes[i]; pSF.SetTime(t); gSF.Evaluate(0f);
                            Vector3 shinDir = (lFoot.position - lLower.position).normalized;
                            float shinElDeg = Mathf.Asin(Mathf.Clamp(shinDir.y, -1f, 1f)) * Mathf.Rad2Deg;
                            kUL[i] = new Keyframe(t, Mathf.Clamp(cUL.Evaluate(t) - shinElDeg / 90f, -0.96f, 0.45f));
                        }
                        gSF.Destroy();
                        kUL[sampleTimes.Length - 1] = new Keyframe(sampleTimes[sampleTimes.Length - 1], kUL[0].value);
                        SetSmoothCurve(clip, bLUL_FB, kUL);
                        SetSmoothCurve(clip, bRUL_FB, kUL);
                    }
                }
                LockHipsPass(2);
            }

            // Optional cyclic zero-phase Gaussian smoothing of arm/shoulder/hand turnaround corners (eliminates V-corner jerks while preserving peak pose!)
            if (armSmoothPasses > 0)
            {
                var allBindings = AnimationUtility.GetCurveBindings(clip);
                foreach (var b in allBindings)
                {
                    string p = b.propertyName;
                    bool isArmProp =
                        p.Contains("Shoulder") || p.Contains("Arm") || p.Contains("Forearm") ||
                        p.StartsWith("Left Hand", StringComparison.Ordinal) || p.StartsWith("Right Hand", StringComparison.Ordinal) ||
                        p.StartsWith("LeftHand.", StringComparison.Ordinal) || p.StartsWith("RightHand.", StringComparison.Ordinal);
                    if (!isArmProp) continue;
                    var c = AnimationUtility.GetEditorCurve(clip, b);
                    if (c == null) continue;
                    float[] vals = new float[numFrames];
                    float origMin = float.MaxValue, origMax = float.MinValue, mean = 0f;
                    for (int i = 0; i < numFrames; i++)
                    {
                        float v = c.Evaluate(sampleTimes[i]);
                        vals[i] = v;
                        if (v < origMin) origMin = v;
                        if (v > origMax) origMax = v;
                        mean += v;
                    }
                    mean /= numFrames;
                    float origSpan = origMax - origMin;
                    if (origSpan < 1e-4f) continue;

                    for (int pass = 0; pass < armSmoothPasses; pass++)
                    {
                        float[] next = new float[numFrames];
                        for (int i = 0; i < numFrames; i++)
                            next[i] = 0.25f * vals[(i - 1 + numFrames) % numFrames] + 0.50f * vals[i] + 0.25f * vals[(i + 1) % numFrames];
                        vals = next;
                    }

                    // Preserve ~97% of original peak-to-peak amplitude around DC mean so arm pose & clearance stay identical while turnaround corners become sinusoidal
                    float smMin = float.MaxValue, smMax = float.MinValue;
                    for (int i = 0; i < numFrames; i++)
                    {
                        if (vals[i] < smMin) smMin = vals[i];
                        if (vals[i] > smMax) smMax = vals[i];
                    }
                    float smSpan = smMax - smMin;
                    float gain = smSpan > 1e-5f ? Mathf.Clamp((origSpan * 0.97f) / smSpan, 1.0f, 1.35f) : 1.0f;

                    var ks = new Keyframe[numFrames + 1];
                    for (int i = 0; i < numFrames; i++)
                        ks[i] = new Keyframe(sampleTimes[i], mean + (vals[i] - mean) * gain);
                    ks[numFrames] = new Keyframe(sampleTimes[numFrames], ks[0].value);
                    SetSmoothCurve(clip, b, ks);
                }
            }

            // Optional Hands-Behind-Head Supporting Pose Pass (head-tracking anatomical 2-bone Arm IK baked via HumanPoseHandler)
            if (handsBehindHead)
            {
                ApplyHandsBehindHeadPass(animator, clip, sampleTimes, newName);
                LockHipsPass(2);
            }

            // Pass B: Lock Knee midpoint world position on EVERY frame (0.0mm wobble!) + ground lowest mesh to y = 0.000m
            for (int iter = 0; iter < 4; iter++)
            {
                var cTx = AnimationUtility.GetEditorCurve(clip, bRootTx);
                var cTy = AnimationUtility.GetEditorCurve(clip, bRootTy);
                var cTz = AnimationUtility.GetEditorCurve(clip, bRootTz);
                var kTx = new Keyframe[sampleTimes.Length]; var kTy = new Keyframe[sampleTimes.Length]; var kTz = new Keyframe[sampleTimes.Length];

                var gP = PlayableGraph.Create("VmdWorldLockKnee"); gP.SetTimeUpdateMode(DirectorUpdateMode.Manual);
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

                var gFK = PlayableGraph.Create("VmdWorldFootFK"); gFK.SetTimeUpdateMode(DirectorUpdateMode.Manual);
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

                    var gIK = PlayableGraph.Create("VmdWorldSyncFootT"); gIK.SetTimeUpdateMode(DirectorUpdateMode.Manual);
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

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.loopBlend = false;
            settings.loopBlendOrientation = true;
            settings.loopBlendPositionY = true;
            settings.loopBlendPositionXZ = true;
            settings.keepOriginalOrientation = true;
            settings.keepOriginalPositionY = true;
            settings.keepOriginalPositionXZ = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            if (File.Exists(Path.GetFullPath(Path.Combine(Application.dataPath, "..", outAssetPath))))
                AssetDatabase.DeleteAsset(outAssetPath);
            AssetDatabase.CreateAsset(clip, outAssetPath);

            // 4. Lower-body lock + world upper-body fidelity verification (FootIK=ON & OFF)
            {
                var gV = PlayableGraph.Create("VmdWorldVerifyLower"); gV.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var oV = AnimationPlayableOutput.Create(gV, "Anim", animator);
                var pV = AnimationClipPlayable.Create(gV, clip); pV.SetApplyFootIK(true); pV.SetApplyPlayableIK(false);
                oV.SetSourcePlayable(pV); gV.Play();

                Quaternion hipsRot0 = Quaternion.identity;
                Vector3 kneeMid0 = Vector3.zero;
                float maxHipsDriftDeg = 0f, maxKneeDriftMm = 0f, shinEl0 = 0f, minMeshY = float.MaxValue;
                float minLean = 999f, maxLean = -999f, minHeadEl = 999f, maxHeadEl = -999f;
                for (int i = 0; i < sampleTimes.Length; i++)
                {
                    pV.SetTime(sampleTimes[i]); gV.Evaluate(0f);
                    Vector3 km = (lLower.position + rLower.position) * 0.5f;
                    Vector3 spineSeg = (chest.position - spineOrigin.position).normalized;
                    float lean = Mathf.Atan2(spineSeg.z, Mathf.Max(1e-4f, spineSeg.y)) * Mathf.Rad2Deg;
                    minLean = Mathf.Min(minLean, lean); maxLean = Mathf.Max(maxLean, lean);
                    if (head != null)
                    {
                        float hEl = Mathf.Asin(Mathf.Clamp(head.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                        minHeadEl = Mathf.Min(minHeadEl, hEl); maxHeadEl = Mathf.Max(maxHeadEl, hEl);
                    }
                    if (i == 0)
                    {
                        hipsRot0 = hips.rotation;
                        kneeMid0 = km;
                        Vector3 sd = (lFoot.position - lLower.position).normalized;
                        shinEl0 = Mathf.Asin(Mathf.Clamp(sd.y, -1f, 1f)) * Mathf.Rad2Deg;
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

                float maxKneeDriftFkMm = 0f;
                {
                    var gVF = PlayableGraph.Create("VmdWorldVerifyLowerFK"); gVF.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var oVF = AnimationPlayableOutput.Create(gVF, "Anim", animator);
                    var pVF = AnimationClipPlayable.Create(gVF, clip); pVF.SetApplyFootIK(false); pVF.SetApplyPlayableIK(false);
                    oVF.SetSourcePlayable(pVF); gVF.Play();
                    Vector3 km0 = Vector3.zero;
                    for (int i = 0; i < sampleTimes.Length; i++)
                    {
                        pVF.SetTime(sampleTimes[i]); gVF.Evaluate(0f);
                        Vector3 km = (lLower.position + rLower.position) * 0.5f;
                        if (i == 0) km0 = km;
                        maxKneeDriftFkMm = Mathf.Max(maxKneeDriftFkMm, Vector3.Distance(km0, km) * 1000f);
                    }
                    gVF.Destroy();
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "VMD_LOWER_LOCK[{0}]: Len={1:F3}s Frames={2} HipsPitch={3:F1}deg SpineLean=[{4:F1}..{5:F1}]deg (SpineErr={6:F2}deg) HeadEl=[{7:+0.0;-0.0}..{8:+0.0;-0.0}]deg HipsRotDrift={9:F3}deg KneeDrift(IK={10:F2},FK={11:F2}mm) ShinEl={12:F2}deg MinMeshY={13:F4}m",
                    newName, clip.length, numFrames, avgHipsPitchDeg, minLean, maxLean, maxSpineErrDeg, minHeadEl, maxHeadEl, maxHipsDriftDeg, maxKneeDriftMm, maxKneeDriftFkMm, shinEl0, minMeshY));
            }

            UnityEngine.Object.DestroyImmediate(tmpBake);
            return clip;
        }

        private static void ApplyHandsBehindHeadPass(
            Animator animator,
            AnimationClip clip,
            float[] sampleTimes,
            string clipName)
        {
            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            Transform lUpper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform rUpper = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform lLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform rLower = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            Transform lEye = animator.GetBoneTransform(HumanBodyBones.LeftEye);
            Transform rEye = animator.GetBoneTransform(HumanBodyBones.RightEye);
            if (chest == null || head == null || lUpper == null || rUpper == null || lLower == null || rLower == null || lHand == null || rHand == null)
            {
                Debug.LogWarning("HEAD_HAND_DIAG: Missing required arm/head bones for handsBehindHead pass.");
                return;
            }

            int n = sampleTimes.Length;

            // 1. Seed natural raised & slightly retracted shoulders + anatomical elbow-bent calibration pose
            void SetConstMuscle(string prop, float val)
            {
                var ks = new Keyframe[n];
                for (int i = 0; i < n; i++) ks[i] = new Keyframe(sampleTimes[i], val);
                SetSmoothCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), prop), ks);
            }
            SetConstMuscle("Left Shoulder Down-Up",     +0.45f);
            SetConstMuscle("Right Shoulder Down-Up",    +0.45f);
            SetConstMuscle("Left Shoulder Front-Back",  -0.38f);
            SetConstMuscle("Right Shoulder Front-Back", -0.38f);
            SetConstMuscle("Left Arm Down-Up",           0.00f);
            SetConstMuscle("Right Arm Down-Up",          0.00f);
            SetConstMuscle("Left Arm Front-Back",        0.00f);
            SetConstMuscle("Right Arm Front-Back",       0.00f);
            SetConstMuscle("Left Arm Twist In-Out",      0.00f);
            SetConstMuscle("Right Arm Twist In-Out",     0.00f);
            SetConstMuscle("Left Forearm Stretch",      -0.60f);
            SetConstMuscle("Right Forearm Stretch",     -0.60f);
            SetConstMuscle("Left Forearm Twist In-Out",  0.00f);
            SetConstMuscle("Right Forearm Twist In-Out", 0.00f);
            SetConstMuscle("Left Hand Down-Up",          0.00f);
            SetConstMuscle("Right Hand Down-Up",         0.00f);
            SetConstMuscle("Left Hand In-Out",           0.00f);
            SetConstMuscle("Right Hand In-Out",          0.00f);

            // 2. Calibrate local hand palm frames, anatomical elbow hinge frames, head basis & real occiput mesh surface at t=0
            Vector3 lFingerLocal, lPalmInLocal, rFingerLocal, rPalmInLocal;
            Vector3 lUpAxisLocal, lUpBendNrmLocal, rUpAxisLocal, rUpBendNrmLocal;
            Vector3 lLoAxisLocal, lLoPalmRefLocal, rLoAxisLocal, rLoPalmRefLocal;
            Vector3 hRightLocal, hUpLocal, hFwdLocal;
            float occiputBackZ = -0.105f;
            float headHalfWidthX = 0.082f;
            float occiputSpanYMin = 0.02f, occiputSpanYMax = 0.15f;
            {
                var g0 = PlayableGraph.Create("HandsBehindHeadCalib"); g0.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var o0 = AnimationPlayableOutput.Create(g0, "Anim", animator);
                var p0 = AnimationClipPlayable.Create(g0, clip); p0.SetApplyFootIK(false); p0.SetApplyPlayableIK(false);
                o0.SetSourcePlayable(p0); g0.Play();
                p0.SetTime(sampleTimes[0]); g0.Evaluate(0f);

                ComputeHandPalmLocalFrame(
                    lHand,
                    animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal),
                    animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal),
                    animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal),
                    true, out lFingerLocal, out lPalmInLocal);
                ComputeHandPalmLocalFrame(
                    rHand,
                    animator.GetBoneTransform(HumanBodyBones.RightIndexProximal),
                    animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal),
                    animator.GetBoneTransform(HumanBodyBones.RightLittleProximal),
                    false, out rFingerLocal, out rPalmInLocal);

                // Measure TRUE anatomical elbow hinge bending plane in UpperArm local space (from Forearm Stretch = -0.60!)
                void MeasureArmHingeLocal(Transform up, Transform lo, Transform hd, Vector3 palmInLoc,
                    out Vector3 upAxisLoc, out Vector3 upBendNrmLoc, out Vector3 loAxisLoc, out Vector3 loPalmRefLoc)
                {
                    Vector3 uDirW = (lo.position - up.position).normalized;
                    Vector3 lDirW = (hd.position - lo.position).normalized;
                    Vector3 bendNrmW = Vector3.Cross(uDirW, lDirW);
                    if (bendNrmW.sqrMagnitude < 1e-6f) bendNrmW = Vector3.up;
                    bendNrmW.Normalize();
                    upAxisLoc = up.InverseTransformDirection(uDirW).normalized;
                    upBendNrmLoc = up.InverseTransformDirection(bendNrmW).normalized;

                    Vector3 palmW0 = hd.TransformDirection(palmInLoc).normalized;
                    Vector3 palmPerpW = Vector3.ProjectOnPlane(palmW0, lDirW);
                    if (palmPerpW.sqrMagnitude < 1e-6f) palmPerpW = bendNrmW;
                    palmPerpW.Normalize();
                    loAxisLoc = lo.InverseTransformDirection(lDirW).normalized;
                    loPalmRefLoc = lo.InverseTransformDirection(palmPerpW).normalized;
                }
                MeasureArmHingeLocal(lUpper, lLower, lHand, lPalmInLocal, out lUpAxisLocal, out lUpBendNrmLocal, out lLoAxisLocal, out lLoPalmRefLocal);
                MeasureArmHingeLocal(rUpper, rLower, rHand, rPalmInLocal, out rUpAxisLocal, out rUpBendNrmLocal, out rLoAxisLocal, out rLoPalmRefLocal);

                Vector3 wRight = (lEye != null && rEye != null && (rEye.position - lEye.position).sqrMagnitude > 1e-6f)
                    ? (rEye.position - lEye.position).normalized
                    : Vector3.right;
                Vector3 wUp = Vector3.ProjectOnPlane(head.position - chest.position, wRight);
                if (wUp.sqrMagnitude < 1e-6f) wUp = Vector3.up;
                wUp.Normalize();
                Vector3 wFwd = Vector3.Cross(wRight, wUp).normalized;
                if (Vector3.Dot(wFwd, Vector3.forward) < 0f) { wFwd = -wFwd; wRight = -wRight; }
                wUp = Vector3.Cross(wFwd, wRight).normalized;

                hRightLocal = head.InverseTransformDirection(wRight).normalized;
                hUpLocal    = head.InverseTransformDirection(wUp).normalized;
                hFwdLocal   = head.InverseTransformDirection(wFwd).normalized;

                var smrs = animator.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                var bakeMesh = new Mesh();
                float minBackZ = 0f;
                float maxSideX = 0f;
                int occHits = 0;
                var smrNames = new List<string>();
                foreach (var smr in smrs)
                {
                    if (smr == null || smr.sharedMesh == null) continue;
                    string sn = smr.name.ToLowerInvariant();
                    bool isHairBase = sn.Contains("hair_base");
                    bool isHair = !isHairBase && (sn.Contains("hair") || sn.Contains("twin") || sn.Contains("tail") || sn.Contains("ribbon"));
                    if (sn.Contains("cloth") || sn.Contains("bra") || sn.Contains("eye") || sn.Contains("lash") || sn.Contains("brow"))
                        continue;
                    bool prevR = smr.forceMatrixRecalculationPerRender;
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.BakeMesh(bakeMesh);
                    smr.forceMatrixRecalculationPerRender = prevR;
                    var verts = bakeMesh.vertices;
                    var l2w = smr.transform.localToWorldMatrix;
                    float smrMinZ = 999f, smrMaxZ = -999f, smrMaxX = 0f;
                    int smrHits = 0;
                    for (int vi = 0; vi < verts.Length; vi++)
                    {
                        Vector3 wp = l2w.MultiplyPoint3x4(verts[vi]);
                        Vector3 rel = wp - head.position;
                        float hx = Vector3.Dot(rel, wRight);
                        float hy = Vector3.Dot(rel, wUp);
                        float hz = Vector3.Dot(rel, wFwd);
                        if (hy >= occiputSpanYMin && hy <= occiputSpanYMax && Mathf.Abs(hx) <= 0.13f && hz > -0.22f && hz < 0.16f)
                        {
                            if (Mathf.Abs(hx) <= 0.06f && hz < smrMinZ) smrMinZ = hz;
                            if (Mathf.Abs(hx) <= 0.06f && hz > smrMaxZ) smrMaxZ = hz;
                            if (Mathf.Abs(hx) > smrMaxX && hz < 0.03f) smrMaxX = Mathf.Abs(hx);
                            if (!isHair && hz < -0.02f)
                            {
                                if (Mathf.Abs(hx) <= 0.055f && hz < minBackZ) minBackZ = hz;
                                if (Mathf.Abs(hx) > maxSideX && hz < 0.02f) maxSideX = Mathf.Abs(hx);
                                occHits++;
                            }
                            smrHits++;
                        }
                    }
                    if (smrHits > 0) smrNames.Add($"{smr.name}(hits={smrHits},z=[{smrMinZ:F3}..{smrMaxZ:F3}],x={smrMaxX:F3})");
                }
                UnityEngine.Object.DestroyImmediate(bakeMesh);
                if (occHits >= 12 && minBackZ < -0.065f)
                {
                    occiputBackZ = Mathf.Clamp(minBackZ, -0.125f, -0.082f);
                    headHalfWidthX = Mathf.Clamp(maxSideX, 0.072f, 0.098f);
                }
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "HEAD_OCCIPUT_MEASURE[{0}]: Hits={1} OcciputBackZ={2:F4}m HeadHalfW={3:F4}m Sources=[{4}]",
                    clipName, occHits, occiputBackZ, headHalfWidthX, string.Join(", ", smrNames)));
                g0.Destroy();
            }

            // 3. Map HumanTrait muscles to clip property names for 9-DOF shoulder/arm/forearm/hand muscle-space DLS-IK
            int muscleCount = HumanTrait.MuscleCount;
            string[] muscleProps = new string[muscleCount];
            var propToMuscleIdx = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int m = 0; m < muscleCount; m++)
            {
                string prop = MuscleNameToClipProp(HumanTrait.MuscleName[m]);
                muscleProps[m] = prop;
                propToMuscleIdx[prop] = m;
            }

            string[] lChainNames = {
                "Left Shoulder Down-Up", "Left Shoulder Front-Back",
                "Left Arm Down-Up", "Left Arm Front-Back", "Left Arm Twist In-Out",
                "Left Forearm Stretch", "Left Forearm Twist In-Out",
                "Left Hand Down-Up", "Left Hand In-Out"
            };
            string[] rChainNames = {
                "Right Shoulder Down-Up", "Right Shoulder Front-Back",
                "Right Arm Down-Up", "Right Arm Front-Back", "Right Arm Twist In-Out",
                "Right Forearm Stretch", "Right Forearm Twist In-Out",
                "Right Hand Down-Up", "Right Hand In-Out"
            };
            int[] lChainIdx = lChainNames.Select(nm => propToMuscleIdx[nm]).ToArray();
            int[] rChainIdx = rChainNames.Select(nm => propToMuscleIdx[nm]).ToArray();
            var targetMuscleIndices = new List<int>();
            targetMuscleIndices.AddRange(lChainIdx);
            targetMuscleIndices.AddRange(rChainIdx);

            var bakedArmKeys = new Dictionary<int, Keyframe[]>();
            foreach (int mi in targetMuscleIndices) bakedArmKeys[mi] = new Keyframe[n];

            var targetWrL = new Vector3[n];
            var targetWrR = new Vector3[n];
            var poseHandler = new HumanPoseHandler(animator.avatar, animator.transform);
            var hp = new HumanPose { muscles = new float[muscleCount] };

            float occY = 0.068f;
            float occZ = occiputBackZ - 0.012f;
            float occX = 0.030f;
            float wristToPalmLen = 0.048f;

            // Log default Unity Humanoid degree limits for arm muscles so range usage is transparent
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "HEAD_HAND_LIMITS: ArmDU=[{0:F0}..{1:F0}] ArmFB=[{2:F0}..{3:F0}] ArmTw=[{4:F0}..{5:F0}] FaSt=[{6:F0}..{7:F0}] FaTw=[{8:F0}..{9:F0}]",
                HumanTrait.GetMuscleDefaultMin(lChainIdx[2]), HumanTrait.GetMuscleDefaultMax(lChainIdx[2]),
                HumanTrait.GetMuscleDefaultMin(lChainIdx[3]), HumanTrait.GetMuscleDefaultMax(lChainIdx[3]),
                HumanTrait.GetMuscleDefaultMin(lChainIdx[4]), HumanTrait.GetMuscleDefaultMax(lChainIdx[4]),
                HumanTrait.GetMuscleDefaultMin(lChainIdx[5]), HumanTrait.GetMuscleDefaultMax(lChainIdx[5]),
                HumanTrait.GetMuscleDefaultMin(lChainIdx[6]), HumanTrait.GetMuscleDefaultMax(lChainIdx[6])));

            // Multi-start warm vectors (9-DOF per side) so frame 0 finds the global ergonomic optimum without local minima
            float[] warmL = new float[9];
            float[] warmR = new float[9];
            float[] prefM = { +0.40f, -0.25f, +0.65f, -0.10f, 0.00f, -0.75f, 0.00f, 0.0f, 0.0f };
            float dlsMaxErrL = 0f, dlsMaxErrR = 0f;

            {
                var gIK = PlayableGraph.Create("HandsBehindHeadSolve"); gIK.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var oIK = AnimationPlayableOutput.Create(gIK, "Anim", animator);
                var pIK = AnimationClipPlayable.Create(gIK, clip); pIK.SetApplyFootIK(false); pIK.SetApplyPlayableIK(false);
                oIK.SetSourcePlayable(pIK); gIK.Play();

                for (int i = 0; i < n; i++)
                {
                    float t = sampleTimes[i];
                    pIK.SetTime(t); gIK.Evaluate(0f);

                    Vector3 hRight = head.TransformDirection(hRightLocal).normalized;
                    Vector3 hUp    = head.TransformDirection(hUpLocal).normalized;
                    Vector3 hFwd   = head.TransformDirection(hFwdLocal).normalized;

                    Vector3 cRight = Vector3.ProjectOnPlane(rUpper.position - lUpper.position, Vector3.up);
                    if (cRight.sqrMagnitude < 1e-6f) cRight = Vector3.right;
                    cRight.Normalize();
                    Vector3 cUp = Vector3.up;
                    Vector3 cFwd = Vector3.Cross(cRight, cUp).normalized;
                    if (Vector3.Dot(cFwd, Vector3.forward) < 0f) cFwd = -cFwd;

                    poseHandler.GetHumanPose(ref hp);

                    float SolveSideDls(
                        float sideSign, int[] chainIdx, float[] warm,
                        Transform upperArm, Transform lowerArm, Transform hand,
                        Vector3 fLoc, Vector3 pLoc, out Vector3 outWrTarget)
                    {
                        // Express occiput wrist/palm/finger targets in Head-local basis so COM shifts during SetHumanPose introduce 0.0mm error!
                        Vector3 palmInH = (Vector3.forward * 0.92f - Vector3.right * (sideSign * 0.36f) - Vector3.up * 0.12f).normalized;
                        Vector3 rawFingerH = (-Vector3.right * (sideSign * 0.88f) + Vector3.up * 0.28f - Vector3.forward * 0.36f).normalized;
                        Vector3 fingerH = Vector3.ProjectOnPlane(rawFingerH, palmInH).normalized;
                        if (fingerH.sqrMagnitude < 1e-6f) fingerH = -Vector3.right * sideSign;
                        palmInH = Vector3.ProjectOnPlane(palmInH, fingerH).normalized;

                        Vector3 palmCenterH = new Vector3(sideSign * occX, occY, occZ);
                        Vector3 wristTargetH = palmCenterH - fingerH * wristToPalmLen;
                        float minWrX = headHalfWidthX * 0.92f;
                        if (Mathf.Abs(wristTargetH.x) < minWrX)
                            wristTargetH.x = sideSign * minWrX;

                        // Wide-open natural elbow guide relative to upperArm (outside & slightly above shoulder, slightly forward so chest stays open)
                        Vector3 desiredElbowOffsetW = cRight * (sideSign * 0.24f) + cUp * 0.08f + cFwd * 0.06f;

                        if (i == 0)
                        {
                            float bestCost = float.MaxValue;
                            float[] bestM = new float[9];
                            float[] duSeeds = { +0.65f, +1.00f };
                            float[] fbSeeds = { -0.45f, 0.0f, +0.45f };
                            float[] twSeeds = { -0.50f, +0.80f, +1.40f };
                            foreach (float sDu in duSeeds)
                            foreach (float sFb in fbSeeds)
                            foreach (float sTw in twSeeds)
                            {
                                float[] cand = { +0.40f, -0.25f, sDu, sFb, sTw, -0.80f, 0.0f, 0.0f, 0.0f };
                                float cost = SolveArmMuscleDlsIK(
                                    poseHandler, ref hp, chainIdx, cand, prefM,
                                    head, hRightLocal, hUpLocal, hFwdLocal,
                                    upperArm, lowerArm, hand, fLoc, pLoc,
                                    wristTargetH, desiredElbowOffsetW, fingerH, palmInH, 22);
                                if (cost < bestCost)
                                {
                                    bestCost = cost;
                                    Array.Copy(cand, bestM, 9);
                                }
                            }
                            Array.Copy(bestM, warm, 9);
                            SolveArmMuscleDlsIK(
                                poseHandler, ref hp, chainIdx, warm, prefM,
                                head, hRightLocal, hUpLocal, hFwdLocal,
                                upperArm, lowerArm, hand, fLoc, pLoc,
                                wristTargetH, desiredElbowOffsetW, fingerH, palmInH, 22);
                        }
                        else
                        {
                            SolveArmMuscleDlsIK(
                                poseHandler, ref hp, chainIdx, warm, prefM,
                                head, hRightLocal, hUpLocal, hFwdLocal,
                                upperArm, lowerArm, hand, fLoc, pLoc,
                                wristTargetH, desiredElbowOffsetW, fingerH, palmInH, 14);
                        }

                        // Record target wrist in live world coords after solve
                        Vector3 hr = head.TransformDirection(hRightLocal).normalized;
                        Vector3 hu = head.TransformDirection(hUpLocal).normalized;
                        Vector3 hf = head.TransformDirection(hFwdLocal).normalized;
                        outWrTarget = head.position + hr * wristTargetH.x + hu * wristTargetH.y + hf * wristTargetH.z;
                        return Vector3.Distance(hand.position, outWrTarget) * 1000f;
                    }

                    dlsMaxErrL = Mathf.Max(dlsMaxErrL, SolveSideDls(-1f, lChainIdx, warmL, lUpper, lLower, lHand, lFingerLocal, lPalmInLocal, out targetWrL[i]));
                    dlsMaxErrR = Mathf.Max(dlsMaxErrR, SolveSideDls(+1f, rChainIdx, warmR, rUpper, rLower, rHand, rFingerLocal, rPalmInLocal, out targetWrR[i]));

                    for (int k = 0; k < lChainIdx.Length; k++)
                    {
                        bakedArmKeys[lChainIdx[k]][i] = new Keyframe(t, warmL[k]);
                        bakedArmKeys[rChainIdx[k]][i] = new Keyframe(t, warmR[k]);
                    }
                }
                gIK.Destroy();
            }

            float maxAbsArmMuscle = 0f;
            var muscleLogParts = new List<string>();
            foreach (int mi in targetMuscleIndices)
            {
                var ks = bakedArmKeys[mi];
                ks[n - 1] = new Keyframe(sampleTimes[n - 1], ks[0].value);
                float mnV = 99f, mxV = -99f;
                for (int i = 0; i < n; i++)
                {
                    float v = ks[i].value;
                    if (v < mnV) mnV = v;
                    if (v > mxV) mxV = v;
                    maxAbsArmMuscle = Mathf.Max(maxAbsArmMuscle, Mathf.Abs(v));
                }
                SetSmoothCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), muscleProps[mi]), ks);
                if (muscleProps[mi].StartsWith("Left ", StringComparison.Ordinal))
                    muscleLogParts.Add($"{muscleProps[mi].Substring(5)}=[{mnV:F2}..{mxV:F2}]");
            }
            Debug.Log($"HEAD_HAND_MUSCLES[{clipName}]: {string.Join(" ", muscleLogParts)}");

            // Gently cupped open fingers cradling the back of the head
            string[] handPrefixes = { "LeftHand.", "RightHand." };
            string[] fourFingers = { "Index", "Middle", "Ring", "Little" };
            foreach (string hPref in handPrefixes)
            {
                SetConstMuscle(hPref + "Thumb.1 Stretched", +0.25f);
                SetConstMuscle(hPref + "Thumb.Spread",      +0.20f);
                SetConstMuscle(hPref + "Thumb.2 Stretched", +0.35f);
                SetConstMuscle(hPref + "Thumb.3 Stretched", +0.40f);
                foreach (string fg in fourFingers)
                {
                    SetConstMuscle(hPref + fg + ".1 Stretched", +0.55f);
                    SetConstMuscle(hPref + fg + ".Spread",      +0.05f);
                    SetConstMuscle(hPref + fg + ".2 Stretched", +0.45f);
                    SetConstMuscle(hPref + fg + ".3 Stretched", +0.40f);
                }
            }

            // 4. Verify actual post-muscle hand-behind-head accuracy & occiput clearance
            {
                var gCheck = PlayableGraph.Create("HandsBehindHeadVerify"); gCheck.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var oCheck = AnimationPlayableOutput.Create(gCheck, "Anim", animator);
                var pCheck = AnimationClipPlayable.Create(gCheck, clip); pCheck.SetApplyFootIK(false); pCheck.SetApplyPlayableIK(false);
                oCheck.SetSourcePlayable(pCheck); gCheck.Play();

                float maxWrErrL = 0f, maxWrErrR = 0f;
                Vector3 avgPalmHeadL = Vector3.zero, avgPalmHeadR = Vector3.zero;
                Vector3 avgElL = Vector3.zero, avgElR = Vector3.zero;
                float minPalmBackClearMm = 999f;
                float avgPalmFwdDot = 0f;
                for (int i = 0; i < n; i++)
                {
                    pCheck.SetTime(sampleTimes[i]); gCheck.Evaluate(0f);
                    maxWrErrL = Mathf.Max(maxWrErrL, Vector3.Distance(lHand.position, targetWrL[i]) * 1000f);
                    maxWrErrR = Mathf.Max(maxWrErrR, Vector3.Distance(rHand.position, targetWrR[i]) * 1000f);

                    Vector3 hRight = head.TransformDirection(hRightLocal).normalized;
                    Vector3 hUp    = head.TransformDirection(hUpLocal).normalized;
                    Vector3 hFwd   = head.TransformDirection(hFwdLocal).normalized;

                    Vector3 pL = lHand.position + lHand.TransformDirection(lFingerLocal).normalized * wristToPalmLen;
                    Vector3 pR = rHand.position + rHand.TransformDirection(rFingerLocal).normalized * wristToPalmLen;
                    avgPalmFwdDot += 0.5f * (
                        Vector3.Dot(lHand.TransformDirection(lPalmInLocal).normalized, hFwd) +
                        Vector3.Dot(rHand.TransformDirection(rPalmInLocal).normalized, hFwd));
                    Vector3 relL = pL - head.position;
                    Vector3 relR = pR - head.position;
                    Vector3 hlL = new Vector3(Vector3.Dot(relL, hRight), Vector3.Dot(relL, hUp), Vector3.Dot(relL, hFwd));
                    Vector3 hlR = new Vector3(Vector3.Dot(relR, hRight), Vector3.Dot(relR, hUp), Vector3.Dot(relR, hFwd));
                    avgPalmHeadL += hlL;
                    avgPalmHeadR += hlR;
                    avgElL += lLower.position;
                    avgElR += rLower.position;
                    float clrL = (occiputBackZ - hlL.z) * 1000f;
                    float clrR = (occiputBackZ - hlR.z) * 1000f;
                    minPalmBackClearMm = Mathf.Min(minPalmBackClearMm, Mathf.Min(clrL, clrR));
                }
                gCheck.Destroy();
                avgPalmHeadL /= n; avgPalmHeadR /= n;
                avgElL /= n; avgElR /= n;
                avgPalmFwdDot /= n;

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "HEAD_HAND_DIAG[{0}]: DlsErr(L={1:F1},R={2:F1}mm) ClipErr(L={3:F1},R={4:F1}mm) MinBackClear={5:F1}mm PalmFwdDot={6:F2} MaxArmMuscle={7:F3} | PalmInHead L=({8:+0.000;-0.000},{9:+0.000;-0.000},{10:+0.000;-0.000}) R=({11:+0.000;-0.000},{12:+0.000;-0.000},{13:+0.000;-0.000}) | ElbowW L=({14:F2},{15:F2},{16:F2}) R=({17:F2},{18:F2},{19:F2})",
                    clipName, dlsMaxErrL, dlsMaxErrR, maxWrErrL, maxWrErrR, minPalmBackClearMm, avgPalmFwdDot, maxAbsArmMuscle,
                    avgPalmHeadL.x, avgPalmHeadL.y, avgPalmHeadL.z,
                    avgPalmHeadR.x, avgPalmHeadR.y, avgPalmHeadR.z,
                    avgElL.x, avgElL.y, avgElL.z, avgElR.x, avgElR.y, avgElR.z));
            }
        }

        private static void ComputeHandPalmLocalFrame(
            Transform hand, Transform idxProx, Transform midProx, Transform litProx, bool isLeft,
            out Vector3 fingerLocal, out Vector3 palmInnerLocal)
        {
            Vector3 fW = midProx != null
                ? (midProx.position - hand.position)
                : (idxProx != null ? (idxProx.position - hand.position) : hand.up);
            if (fW.sqrMagnitude < 1e-8f) fW = hand.up;
            fW.Normalize();

            Vector3 rW = (idxProx != null && litProx != null && (idxProx.position - litProx.position).sqrMagnitude > 1e-8f)
                ? (idxProx.position - litProx.position).normalized
                : Vector3.Cross(hand.forward, fW).normalized;

            Vector3 pW = isLeft ? Vector3.Cross(rW, fW) : Vector3.Cross(fW, rW);
            if (pW.sqrMagnitude < 1e-8f) pW = -hand.forward;
            pW.Normalize();

            fingerLocal    = hand.InverseTransformDirection(fW).normalized;
            palmInnerLocal = hand.InverseTransformDirection(pW).normalized;
        }

        private static float SolveArmMuscleDlsIK(
            HumanPoseHandler poseHandler,
            ref HumanPose hp,
            int[] chainIdx,
            float[] mVec,
            float[] prefVec,
            Transform head,
            Vector3 hRightLocal,
            Vector3 hUpLocal,
            Vector3 hFwdLocal,
            Transform upperArm,
            Transform lowerArm,
            Transform hand,
            Vector3 fingerLocal,
            Vector3 palmInLocal,
            Vector3 wristTargetInHead,
            Vector3 desiredElbowOffsetW,
            Vector3 fingerInHead,
            Vector3 palmInHead,
            int maxIters)
        {
            const int D = 9;
            const int R = 12;
            const float eps = 0.012f;
            const float lambda = 0.03f;

            // Real anatomical arm/shoulder limits (Unity Humanoid Arm Twist 1.0 is only ~60 deg, whereas hands-behind-head needs ~95-110 deg external rotation!)
            float[] loLim = { -0.50f, -0.80f, -1.00f, -1.25f, -1.50f, -1.25f, -1.25f, -1.00f, -1.00f };
            float[] hiLim = { +0.90f, +0.50f, +1.35f, +1.25f, +2.00f, +0.90f, +1.25f, +1.00f, +1.00f };
            float[] regW  = { 0.20f, 0.15f, 0.01f, 0.01f, 0.005f, 0.01f, 0.02f, 0.06f, 0.06f };

            float[] r0 = new float[R];
            float[] r1 = new float[R];
            float[,] J = new float[R, D];
            float[,] A = new float[D, D];
            float[] b = new float[D];

            void EvalResidual(float[] curM, ref HumanPose pose, float[] res)
            {
                for (int k = 0; k < D; k++) pose.muscles[chainIdx[k]] = curM[k];
                poseHandler.SetHumanPose(ref pose);

                Vector3 hr = head.TransformDirection(hRightLocal).normalized;
                Vector3 hu = head.TransformDirection(hUpLocal).normalized;
                Vector3 hf = head.TransformDirection(hFwdLocal).normalized;

                Vector3 targetWristW  = head.position + hr * wristTargetInHead.x + hu * wristTargetInHead.y + hf * wristTargetInHead.z;
                Vector3 targetFingerW = (hr * fingerInHead.x + hu * fingerInHead.y + hf * fingerInHead.z).normalized;
                Vector3 targetPalmInW = (hr * palmInHead.x   + hu * palmInHead.y   + hf * palmInHead.z).normalized;
                Vector3 desiredElbowW = upperArm.position + desiredElbowOffsetW;

                Vector3 ew = (hand.position - targetWristW) * 75.0f;
                Vector3 curF = hand.TransformDirection(fingerLocal).normalized;
                Vector3 curP = hand.TransformDirection(palmInLocal).normalized;
                Vector3 ep = (curP - targetPalmInW) * 2.0f;
                Vector3 ef = (curF - targetFingerW) * 1.5f;
                Vector3 ee = (lowerArm.position - desiredElbowW) * 1.2f;

                res[0] = ew.x; res[1] = ew.y; res[2] = ew.z;
                res[3] = ep.x; res[4] = ep.y; res[5] = ep.z;
                res[6] = ef.x; res[7] = ef.y; res[8] = ef.z;
                res[9] = ee.x; res[10] = ee.y; res[11] = ee.z;
            }

            float[] tmpM = new float[D];
            for (int iter = 0; iter < maxIters; iter++)
            {
                EvalResidual(mVec, ref hp, r0);
                for (int k = 0; k < D; k++)
                {
                    Array.Copy(mVec, tmpM, D);
                    float step = (mVec[k] + eps <= hiLim[k]) ? eps : -eps;
                    tmpM[k] += step;
                    EvalResidual(tmpM, ref hp, r1);
                    float invS = 1f / step;
                    for (int ri = 0; ri < R; ri++) J[ri, k] = (r1[ri] - r0[ri]) * invS;
                }

                for (int i = 0; i < D; i++)
                {
                    float bi = regW[i] * (mVec[i] - prefVec[i]);
                    for (int ri = 0; ri < R; ri++) bi += J[ri, i] * r0[ri];
                    b[i] = -bi;

                    for (int j = 0; j < D; j++)
                    {
                        float aij = (i == j) ? (lambda + regW[i]) : 0f;
                        for (int ri = 0; ri < R; ri++) aij += J[ri, i] * J[ri, j];
                        A[i, j] = aij;
                    }
                }

                if (!SolveLinearSystem(A, b, D, out float[] dm)) break;
                float maxStep = 0f;
                for (int k = 0; k < D; k++)
                {
                    float clampedDelta = Mathf.Clamp(dm[k], -0.30f, 0.30f);
                    mVec[k] = Mathf.Clamp(mVec[k] + clampedDelta, loLim[k], hiLim[k]);
                    maxStep = Mathf.Max(maxStep, Mathf.Abs(clampedDelta));
                }
                if (maxStep < 1e-4f) break;
            }
            EvalResidual(mVec, ref hp, r0);
            float cost = 0f;
            for (int ri = 0; ri < R; ri++) cost += r0[ri] * r0[ri];
            return cost;
        }

        private static bool SolveLinearSystem(float[,] A, float[] b, int n, out float[] x)
        {
            x = new float[n];
            float[,] M = new float[n, n + 1];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++) M[i, j] = A[i, j];
                M[i, n] = b[i];
            }
            for (int col = 0; col < n; col++)
            {
                int piv = col;
                float maxV = Mathf.Abs(M[col, col]);
                for (int r = col + 1; r < n; r++)
                {
                    float v = Mathf.Abs(M[r, col]);
                    if (v > maxV) { maxV = v; piv = r; }
                }
                if (maxV < 1e-9f) return false;
                if (piv != col)
                {
                    for (int j = col; j <= n; j++)
                    {
                        float tmp = M[col, j]; M[col, j] = M[piv, j]; M[piv, j] = tmp;
                    }
                }
                float invP = 1f / M[col, col];
                for (int r = col + 1; r < n; r++)
                {
                    float f = M[r, col] * invP;
                    for (int j = col; j <= n; j++) M[r, j] -= f * M[col, j];
                }
            }
            for (int i = n - 1; i >= 0; i--)
            {
                float s = M[i, n];
                for (int j = i + 1; j < n; j++) s -= M[i, j] * x[j];
                x[i] = s / M[i, i];
            }
            return true;
        }

        private static string MuscleNameToClipProp(string muscleName)
        {
            string[] sides = { "Left ", "Right " };
            string[] handPrefixes = { "LeftHand.", "RightHand." };
            string[] fingers = { "Thumb ", "Index ", "Middle ", "Ring ", "Little " };
            for (int s = 0; s < 2; s++)
            {
                if (!muscleName.StartsWith(sides[s], StringComparison.Ordinal)) continue;
                string rest = muscleName.Substring(sides[s].Length);
                foreach (string fg in fingers)
                {
                    if (rest.StartsWith(fg, StringComparison.Ordinal))
                    {
                        return handPrefixes[s] + fg.TrimEnd(' ') + "." + rest.Substring(fg.Length);
                    }
                }
            }
            return muscleName;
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
            preSettings.loopBlendOrientation = true;
            preSettings.loopBlendPositionY = true;
            preSettings.loopBlendPositionXZ = true;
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

        private static string RunExternalBreastGrabDiagnostic(
            GameObject go,
            AnimationClip clip,
            string label,
            bool isLeft,
            ExternalBreastHoldParams hold,
            bool enableFingerDimples,
            GameObject externalHandsPrefab = null,
            float backDepthMeters = 0.006f,
            float handScaleOverride = 0f,
            float oppSpreadMeters = 0.013f,
            float oppSpreadYawDeg = 19.0f,
            string nipplePlugSide = "none")
        {
            var anim = go.GetComponentInChildren<Animator>(true);
            var sb = go.GetComponentInChildren<SoftBodyBreastController>(true);
            var gpz = go.GetComponentInChildren<GPZOpenXRContactBridge>(true);
            var springBones = go.GetComponentsInChildren<VRM.VRMSpringBone>(true);
            var bodySmr = FindBodySkinnedMesh(go);
            if (anim == null || sb == null || bodySmr == null)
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
            sb.ClearExternalBreastHolds();
            sb.ResetSimulationState();
            sb.StepSoftBody(1f / 30f);
            if (gpz != null)
            {
                gpz.CacheReferences();
                gpz.CalibrateCleavageSockets(true);
                gpz.SetExternalTwoHandBreastGrab(false);
            }

            var restEdgesL = new List<(int a, int b, float restLen)>();
            var restEdgesR = new List<(int a, int b, float restLen)>();
            var leftOnlyVerts = new List<int>();
            var rightOnlyVerts = new List<int>();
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
                var inL = new bool[bws.Length];
                var inR = new bool[bws.Length];
                for (int vi = 0; vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    float wL = (bLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                               (bLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wR = (bRSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bRSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                               (bRSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bRSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wL >= 0.35f && wR < 0.05f) { inL[vi] = true; leftOnlyVerts.Add(vi); }
                    if (wR >= 0.35f && wL < 0.05f) { inR[vi] = true; rightOnlyVerts.Add(vi); }
                }
                bodySmr.BakeMesh(tmpMesh);
                var rv = tmpMesh.vertices;
                var tris = bodySmr.sharedMesh.triangles;
                var seenL = new HashSet<long>();
                var seenR = new HashSet<long>();
                for (int ti = 0; ti < tris.Length; ti += 3)
                {
                    int i0 = tris[ti], i1 = tris[ti + 1], i2 = tris[ti + 2];
                    int[] pa = { i0, i1, i2 };
                    int[] pb = { i1, i2, i0 };
                    if (inL[i0] && inL[i1] && inL[i2])
                    {
                        for (int e = 0; e < 3; e++)
                        {
                            int a = Mathf.Min(pa[e], pb[e]), b = Mathf.Max(pa[e], pb[e]);
                            if (!seenL.Add(((long)a << 32) | (uint)b)) continue;
                            float rLen = Vector3.Distance(rv[a], rv[b]);
                            if (rLen > 0.004f && restEdgesL.Count < 1800) restEdgesL.Add((a, b, rLen));
                        }
                    }
                    else if (inR[i0] && inR[i1] && inR[i2])
                    {
                        for (int e = 0; e < 3; e++)
                        {
                            int a = Mathf.Min(pa[e], pb[e]), b = Mathf.Max(pa[e], pb[e]);
                            if (!seenR.Add(((long)a << 32) | (uint)b)) continue;
                            float rLen = Vector3.Distance(rv[a], rv[b]);
                            if (rLen > 0.004f && restEdgesR.Count < 1800) restEdgesR.Add((a, b, rLen));
                        }
                    }
                }
            }

            var graph = PlayableGraph.Create("ExtGrabDiag_" + label);
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var animOut = AnimationPlayableOutput.Create(graph, "Anim", anim);
            var playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(true);
            playable.SetApplyPlayableIK(false);
            animOut.SetSourcePlayable(playable);
            graph.Play();

            float dt = 1f / 30f;
            float clipLen = Mathf.Max(0.1f, clip.length);
            int N = Mathf.Clamp(Mathf.RoundToInt(clipLen * 30f), 45, 120);

            float sumTipYL = 0f, sumTipYR = 0f;
            float minTipYL = 999f, maxTipYL = -999f;
            float minTipYR = 999f, maxTipYR = -999f;
            float sumWidthL = 0f, sumWidthR = 0f;
            float maxStrainL = 1f, maxStrainR = 1f;
            int maxCrossVerts = 0;
            float lastSqL = 1f, lastSqR = 1f;
            int lastTouchOther = 0;
            int meshSampleCount = 0;
            float minTipClearMm = 999f;
            Vector3 nipMinW = new Vector3(999f, 999f, 999f), nipMaxW = new Vector3(-999f, -999f, -999f);
            Vector3 nipSumW = Vector3.zero, nipNrmSumW = Vector3.zero;
            int nipSamples = 0;
            float minChestWallZAtNipW = 999f, minTorsoBackZAtNipW = 999f;
            float maxNipZFrame = -999f, minNipZFrame = 999f;
            int idxMaxNipZ = -1, idxMinNipZ = -1;
            float lastOuterGapMm = 0f, lastInnerGapMm = 0f;
            float lastWristUpOuter = 0f, lastWristUpInner = 0f;
            float lastFingerGapOuterMm = 0f, lastFingerGapInnerMm = 0f;
            float lastThumbDegOuter = 0f, lastThumbDegInner = 0f;
            float maxFingerJitterDeg = 0f;
            Transform[] fingerBones = null;
            Quaternion[] prevFingerRots = null;
            float maxPenTargetLHandMm = 0f, maxPenTargetRHandMm = 0f, maxPenOppHandMm = 0f, maxDorsalPenMm = 0f;
            float minGapTargetLHandMm = 999f, minGapTargetRHandMm = 999f, minGapOppHandMm = 999f, minHandToHandMm = 999f;
            int maxPenTargetVerts = 0, maxPenOppVerts = 0;
            int handsTris = 0;
            float appliedHandScale = 0f;
            ExternalTwoHandBreastGrabRig extHandsRig = null;
            GameObject extRigHost = null;
            GameObject nipplePlugGo = null;
            CleavageSocketMode nippleMode = string.Equals(nipplePlugSide, "right", StringComparison.OrdinalIgnoreCase)
                ? CleavageSocketMode.NippleRight
                : (string.Equals(nipplePlugSide, "left", StringComparison.OrdinalIgnoreCase) ? CleavageSocketMode.NippleLeft : CleavageSocketMode.None);
            float nipScanMinZ = 999f, nipScanMaxZ = -999f;
            float minPlugDepthMm = 999f, maxPlugDepthMm = -999f;
            float minTipInGpuMm = 999f, maxBaseInGpuMm = -999f, maxExposedMm = -999f;
            float maxTipBackZMm = -999f, minPlugTipZMm = 999f;
            int plugDentFrames = 0;
            var uSamplesLog = new List<string>(12);
            var tmpHandsMesh = new Mesh();

            try
            {
                sb.SetExternalBreastHold(isLeft, hold);
                if (gpz != null) gpz.SetExternalTwoHandBreastGrab(true, isLeft, hold.weight, enableFingerDimples);
                if (externalHandsPrefab != null)
                {
                    extRigHost = new GameObject("__DiagExtHandsHost");
                    extHandsRig = extRigHost.AddComponent<ExternalTwoHandBreastGrabRig>();
                    extHandsRig.grabBackDepthMeters = backDepthMeters;
                    extHandsRig.handScaleOverride = handScaleOverride;
                    extHandsRig.oppositeOutwardMeters = oppSpreadMeters;
                    extHandsRig.oppositeOutwardYawDeg = oppSpreadYawDeg;
                    extHandsRig.enableOppositeBreastOutwardSpread = (oppSpreadMeters > 1e-4f || oppSpreadYawDeg > 0.1f);
                    extHandsRig.maskToHandsOnly = true;
                    extHandsRig.Initialize(sb, bodySmr, gpz, externalHandsPrefab, false, isLeft);
                    handsTris = extHandsRig.HandsOnlyTriangleCount;
                    appliedHandScale = extHandsRig.AppliedHandScale;
                    fingerBones = extHandsRig.GetAllFingerTransforms();
                    prevFingerRots = new Quaternion[fingerBones.Length];
                }

                for (int w = 0; w < 24; w++)
                {
                    playable.SetTime((w * dt) % clipLen);
                    graph.Evaluate(0f);
                    foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                    sb.StepSoftBody(dt);
                    if (extHandsRig != null) extHandsRig.StepHandsPose();
                    if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                }

                if (nippleMode != CleavageSocketMode.None && gpz != null)
                {
                    nipplePlugGo = new GameObject("__DiagNipplePlug");
                    gpz.activeSocketMode = nippleMode;
                    gpz.worldPlugTransform = nipplePlugGo.transform;
                    gpz.enableSoftPlugTilt = false;
                    gpz.CalibrateNippleSockets(true);

                    // Pre-scan 1 full clip loop to capture exact live nipple Z extrema [nipScanMinZ..nipScanMaxZ]
                    int scanFrames = Mathf.Clamp(Mathf.RoundToInt(clipLen * 30f), 30, 90);
                    for (int sf = 0; sf < scanFrames; sf++)
                    {
                        playable.SetTime(((24 + sf) * dt) % clipLen);
                        graph.Evaluate(0f);
                        foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                        if (extHandsRig != null) extHandsRig.StepHandsPose();
                        if (gpz.GetLiveCleavageSocketWorld(nippleMode, out Vector3 nW, out _))
                        {
                            if (nW.z < nipScanMinZ) nipScanMinZ = nW.z;
                            if (nW.z > nipScanMaxZ) nipScanMaxZ = nW.z;
                        }
                    }
                    // Re-settle 24 frames so measurement loop starts at identical periodic phase
                    for (int w = 0; w < 24; w++)
                    {
                        playable.SetTime((w * dt) % clipLen);
                        graph.Evaluate(0f);
                        foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                        if (extHandsRig != null) extHandsRig.StepHandsPose();
                    }
                }

                for (int f = 0; f < N; f++)
                {
                    playable.SetTime(((24 + f) * dt) % clipLen);
                    graph.Evaluate(0f);
                    foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                    sb.StepSoftBody(dt);
                    if (extHandsRig != null)
                    {
                        extHandsRig.StepHandsPose();
                        float tc = extHandsRig.LastMinTipClearanceMeters * 1000f;
                        if (tc < minTipClearMm) minTipClearMm = tc;
                        lastOuterGapMm = extHandsRig.LastOuterPalmSkinGapMeters * 1000f;
                        lastInnerGapMm = extHandsRig.LastInnerPalmSkinGapMeters * 1000f;
                        lastWristUpOuter = extHandsRig.LastOuterWristUpDot;
                        lastWristUpInner = extHandsRig.LastInnerWristUpDot;
                        lastFingerGapOuterMm = extHandsRig.LastOuterFingerMeanGapMeters * 1000f;
                        lastFingerGapInnerMm = extHandsRig.LastInnerFingerMeanGapMeters * 1000f;
                        lastThumbDegOuter = extHandsRig.LastOuterThumbMinCurlDeg;
                        lastThumbDegInner = extHandsRig.LastInnerThumbMinCurlDeg;
                        if (fingerBones != null && fingerBones.Length > 0)
                        {
                            for (int fb = 0; fb < fingerBones.Length; fb++)
                            {
                                Quaternion curR = fingerBones[fb].localRotation;
                                if (f > 0)
                                {
                                    float dAng = Quaternion.Angle(prevFingerRots[fb], curR);
                                    if (dAng > maxFingerJitterDeg) maxFingerJitterDeg = dAng;
                                }
                                prevFingerRots[fb] = curR;
                            }
                        }
                    }
                    if (nippleMode != CleavageSocketMode.None && nipplePlugGo != null && gpz != null &&
                        gpz.GetLiveCleavageSocketWorld(nippleMode, out Vector3 liveNipW, out Vector3 liveInsDirW))
                    {
                        float uFwd = Mathf.Clamp01((liveNipW.z - nipScanMinZ) / Mathf.Max(0.001f, nipScanMaxZ - nipScanMinZ));
                        gpz.ComputeNipplePlugPoseForPhase(liveNipW, liveInsDirW, uFwd,
                            out Vector3 pBaseW, out Vector3 pTipW, out float pDepthM, out float tipInGpuM, out float baseInGpuM);
                        nipplePlugGo.transform.position = pBaseW;
                        nipplePlugGo.transform.rotation = Quaternion.LookRotation(liveInsDirW, Vector3.up);

                        float dMm = pDepthM * 1000f;
                        if (dMm < minPlugDepthMm) minPlugDepthMm = dMm;
                        if (dMm > maxPlugDepthMm) maxPlugDepthMm = dMm;
                        if (tipInGpuM * 1000f < minTipInGpuMm) minTipInGpuMm = tipInGpuM * 1000f;
                        if (baseInGpuM * 1000f > maxBaseInGpuMm) maxBaseInGpuMm = baseInGpuM * 1000f;
                        float expMm = Mathf.Max(0f, (gpz.nipplePlugLengthMeters - pDepthM) * 1000f);
                        if (expMm > maxExposedMm) maxExposedMm = expMm;
                        if (pTipW.z * 1000f < minPlugTipZMm) minPlugTipZMm = pTipW.z * 1000f;
                        if ((f % 5) == 0 && uSamplesLog.Count < 10) uSamplesLog.Add($"f{f}:{uFwd:F2}");
                    }
                    if (gpz != null)
                    {
                        gpz.ApplyGPZContactsToRenderer();
                        lastSqL = gpz.LastSquishDistL;
                        lastSqR = gpz.LastSquishDistR;
                        lastTouchOther = gpz.LastActiveOtherTouchCount;
                        if (gpz.LastDentActive) plugDentFrames++;
                    }

                    Vector3 tipL = sb.breastTipLeft != null ? sb.breastTipLeft.position : sb.breastLeft.position;
                    Vector3 tipR = sb.breastTipRight != null ? sb.breastTipRight.position : sb.breastRight.position;
                    sumTipYL += tipL.y; sumTipYR += tipR.y;
                    if (tipL.y < minTipYL) minTipYL = tipL.y; if (tipL.y > maxTipYL) maxTipYL = tipL.y;
                    if (tipR.y < minTipYR) minTipYR = tipR.y; if (tipR.y > maxTipYR) maxTipYR = tipR.y;

                    if (f % 3 == 0 && sb.chestBone != null)
                    {
                        bodySmr.BakeMesh(tmpMesh);
                        var vv = tmpMesh.vertices;
                        var l2w = bodySmr.transform.localToWorldMatrix;
                        for (int ei = 0; ei < restEdgesL.Count; ei++)
                        {
                            var e = restEdgesL[ei];
                            float ratio = Vector3.Distance(vv[e.a], vv[e.b]) / e.restLen;
                            if (ratio > maxStrainL) maxStrainL = ratio;
                        }
                        for (int ei = 0; ei < restEdgesR.Count; ei++)
                        {
                            var e = restEdgesR[ei];
                            float ratio = Vector3.Distance(vv[e.a], vv[e.b]) / e.restLen;
                            if (ratio > maxStrainR) maxStrainR = ratio;
                        }
                        float minXL = 999f, maxXL = -999f, minXR = 999f, maxXR = -999f;
                        int cross = 0;
                        for (int i = 0; i < leftOnlyVerts.Count; i++)
                        {
                            Vector3 cp = sb.chestBone.InverseTransformPoint(l2w.MultiplyPoint3x4(vv[leftOnlyVerts[i]]));
                            if (cp.x < minXL) minXL = cp.x; if (cp.x > maxXL) maxXL = cp.x;
                            if (cp.x > 0.002f) cross++;
                        }
                        for (int i = 0; i < rightOnlyVerts.Count; i++)
                        {
                            Vector3 cp = sb.chestBone.InverseTransformPoint(l2w.MultiplyPoint3x4(vv[rightOnlyVerts[i]]));
                            if (cp.x < minXR) minXR = cp.x; if (cp.x > maxXR) maxXR = cp.x;
                            if (cp.x < -0.002f) cross++;
                        }
                        if (cross > maxCrossVerts) maxCrossVerts = cross;
                        if (maxXL > minXL) sumWidthL += (maxXL - minXL);
                        if (maxXR > minXR) sumWidthR += (maxXR - minXR);
                        float maxRVertZ = -999f;
                        Vector3 nipW = Vector3.zero;
                        int nipIdx = -1;
                        var tgtVerts = isLeft ? leftOnlyVerts : rightOnlyVerts;
                        for (int i = 0; i < tgtVerts.Count; i++)
                        {
                            int vi = tgtVerts[i];
                            Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                            if (wp.z > maxRVertZ) { maxRVertZ = wp.z; nipW = wp; nipIdx = vi; }
                        }
                        if (nipIdx >= 0)
                        {
                            nipMinW = Vector3.Min(nipMinW, nipW);
                            nipMaxW = Vector3.Max(nipMaxW, nipW);
                            nipSumW += nipW;
                            nipSamples++;
                            if (nipW.z > maxNipZFrame) { maxNipZFrame = nipW.z; idxMaxNipZ = f; }
                            if (nipW.z < minNipZFrame) { minNipZFrame = nipW.z; idxMinNipZ = f; }
                            // Measure torso/chest back Z behind the nipple line (within 25mm XY of nipple!)
                            float backZ = 999f, chestWallZ = 999f;
                            for (int vi = 0; vi < vv.Length; vi += 2)
                            {
                                Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                                if (Mathf.Abs(wp.x - nipW.x) < 0.025f && Mathf.Abs(wp.y - nipW.y) < 0.025f)
                                {
                                    if (wp.z < backZ) backZ = wp.z;
                                    if (wp.z < nipW.z - 0.03f && wp.z > backZ + 0.05f && wp.z < chestWallZ) chestWallZ = wp.z;
                                }
                            }
                            if (backZ < 900f && backZ < minTorsoBackZAtNipW) minTorsoBackZAtNipW = backZ;
                            // Also estimate breast-root chest-wall Z from rightOnlyVerts minimum Z
                            float rMinZ = 999f;
                            for (int i = 0; i < tgtVerts.Count; i++)
                            {
                                float wz = l2w.MultiplyPoint3x4(vv[tgtVerts[i]]).z;
                                if (wz < rMinZ) rMinZ = wz;
                            }
                            if (rMinZ < minChestWallZAtNipW) minChestWallZAtNipW = rMinZ;
                            tmpMesh.RecalculateNormals();
                            nipNrmSumW += l2w.MultiplyVector(tmpMesh.normals[nipIdx]).normalized;
                        }
                        meshSampleCount++;

                        // Real baked-mesh penetration audit using exact closest-vertex (pos, normal) signed distance!
                        if (extHandsRig != null && extHandsRig.HandsSkinnedMesh != null && (f % 6 == 0))
                        {
                            tmpMesh.RecalculateNormals();
                            var bNorms = tmpMesh.normals;
                            var hSmr = extHandsRig.HandsSkinnedMesh;
                            hSmr.BakeMesh(tmpHandsMesh, false);
                            var hv = tmpHandsMesh.vertices;
                            Vector3 hPos = hSmr.transform.position;
                            Quaternion hRot = hSmr.transform.rotation;
                            var lMask = extHandsRig.LeftHandVertexMask;
                            var rMask = extHandsRig.RightHandVertexMask;

                            // Build live breast world (pos, normal) surface lists for Left and Right breasts
                            var ptsL = new List<Vector3>(leftOnlyVerts.Count / 2 + 1);
                            var nrmL = new List<Vector3>(leftOnlyVerts.Count / 2 + 1);
                            var ptsR = new List<Vector3>(rightOnlyVerts.Count / 2 + 1);
                            var nrmR = new List<Vector3>(rightOnlyVerts.Count / 2 + 1);
                            Vector3 cenL = Vector3.zero, cenR = Vector3.zero;
                            for (int i = 0; i < leftOnlyVerts.Count; i += 2)
                            {
                                int idx = leftOnlyVerts[i];
                                Vector3 wp = l2w.MultiplyPoint3x4(vv[idx]);
                                Vector3 wn = l2w.MultiplyVector(bNorms[idx]).normalized;
                                ptsL.Add(wp); nrmL.Add(wn); cenL += wp;
                            }
                            for (int i = 0; i < rightOnlyVerts.Count; i += 2)
                            {
                                int idx = rightOnlyVerts[i];
                                Vector3 wp = l2w.MultiplyPoint3x4(vv[idx]);
                                Vector3 wn = l2w.MultiplyVector(bNorms[idx]).normalized;
                                ptsR.Add(wp); nrmR.Add(wn); cenR += wp;
                            }
                            if (ptsL.Count > 0) cenL /= ptsL.Count;
                            if (ptsR.Count > 0) cenR /= ptsR.Count;

                            float MeasureSignedDistToBreast(Vector3 queryW, List<Vector3> surfPts, List<Vector3> surfNrms)
                            {
                                if (surfPts.Count == 0) return 0.16f;
                                int best = 0;
                                float bestSq = float.MaxValue;
                                for (int k = 0; k < surfPts.Count; k++)
                                {
                                    float sq = (queryW - surfPts[k]).sqrMagnitude;
                                    if (sq < bestSq) { bestSq = sq; best = k; }
                                }
                                if (bestSq > 0.04f * 0.04f) return Mathf.Sqrt(bestSq);
                                return Vector3.Dot(queryW - surfPts[best], surfNrms[best]);
                            }

                            var targetPts = isLeft ? ptsL : ptsR;
                            var targetNrms = isLeft ? nrmL : nrmR;
                            Vector3 targetCen = isLeft ? cenL : cenR;
                            var oppPts = isLeft ? ptsR : ptsL;
                            var oppNrms = isLeft ? nrmR : nrmL;

                            int penTgtCnt = 0, penOppCnt = 0;
                            float frameMinGapL = 999f, frameMinGapR = 999f, frameMinGapOpp = 999f;
                            Vector3 sumLH = Vector3.zero, sumRH = Vector3.zero;
                            int cntLH = 0, cntRH = 0;
                            float minRHandXChest = 999f;
                            var dMask = extHandsRig.DorsalHandVertexMask;
                            var lhVertsW = new List<Vector3>(256);
                            var rhVertsW = new List<Vector3>(256);
                            for (int vi = 0; vi < hv.Length; vi += 2)
                            {
                                bool isLH = lMask != null && vi < lMask.Length && lMask[vi];
                                bool isRH = rMask != null && vi < rMask.Length && rMask[vi];
                                if (!isLH && !isRH) continue;
                                Vector3 wp = hPos + hRot * hv[vi];
                                if (isLH) { sumLH += wp; cntLH++; if ((vi % 6) == 0) lhVertsW.Add(wp); }
                                if (isRH)
                                {
                                    sumRH += wp; cntRH++;
                                    if ((vi % 6) == 0) rhVertsW.Add(wp);
                                    float rxc = sb.chestBone.InverseTransformPoint(wp).x;
                                    if (rxc < minRHandXChest) minRHandXChest = rxc;
                                }
                                float sdTgtMm = MeasureSignedDistToBreast(wp, targetPts, targetNrms) * 1000f;
                                float penTgtMm = Mathf.Max(0f, -sdTgtMm);
                                bool isDorsal = dMask != null && vi < dMask.Length && dMask[vi];
                                if (isDorsal && penTgtMm > maxDorsalPenMm) maxDorsalPenMm = penTgtMm;
                                if (penTgtMm > 8.0f) penTgtCnt++;
                                if (isLH)
                                {
                                    if (penTgtMm > maxPenTargetLHandMm) maxPenTargetLHandMm = penTgtMm;
                                    if (sdTgtMm < frameMinGapL) frameMinGapL = sdTgtMm;
                                }
                                if (isRH)
                                {
                                    if (penTgtMm > maxPenTargetRHandMm) maxPenTargetRHandMm = penTgtMm;
                                    if (sdTgtMm < frameMinGapR) frameMinGapR = sdTgtMm;
                                }

                                float sdOppMm = MeasureSignedDistToBreast(wp, oppPts, oppNrms) * 1000f;
                                float penOppMm = Mathf.Max(0f, -sdOppMm);
                                if (penOppMm > 1.0f) penOppCnt++;
                                if (penOppMm > maxPenOppHandMm) maxPenOppHandMm = penOppMm;
                                if (sdOppMm < frameMinGapOpp) frameMinGapOpp = sdOppMm;
                            }
                            // Measure exact minimum 3D distance between Male Left Hand and Male Right Hand (target >= 10mm!)
                            float h2hSq = float.MaxValue;
                            Vector3 bestH2HL = Vector3.zero, bestH2HR = Vector3.zero;
                            for (int a = 0; a < lhVertsW.Count; a++)
                            {
                                Vector3 pa = lhVertsW[a];
                                for (int b = 0; b < rhVertsW.Count; b++)
                                {
                                    float sq = (pa - rhVertsW[b]).sqrMagnitude;
                                    if (sq < h2hSq) { h2hSq = sq; bestH2HL = pa; bestH2HR = rhVertsW[b]; }
                                }
                            }
                            if (h2hSq < float.MaxValue)
                            {
                                float h2hMm = Mathf.Sqrt(h2hSq) * 1000f;
                                if (h2hMm < minHandToHandMm) minHandToHandMm = h2hMm;
                            }
                            if (f == 0 && h2hSq < float.MaxValue)
                            {
                                Vector3 cL = sb.chestBone.InverseTransformPoint(bestH2HL) * 1000f;
                                Vector3 cR = sb.chestBone.InverseTransformPoint(bestH2HR) * 1000f;
                                Vector3 cM = sb.chestBone.InverseTransformPoint(targetCen) * 1000f;
                                Debug.Log($"EXT_HAND_H2H[{go.name}]: H2H={Mathf.Sqrt(h2hSq) * 1000f:F1}mm LH_Chest=({cL.x:F0},{cL.y:F0},{cL.z:F0})mm RH_Chest=({cR.x:F0},{cR.y:F0},{cR.z:F0})mm BreastR_Chest=({cM.x:F0},{cM.y:F0},{cM.z:F0})mm");
                            }
                            if (f == 0 && cntLH > 0 && cntRH > 0)
                            {
                                Vector3 cenLH = sumLH / cntLH;
                                Vector3 cenRH = sumRH / cntRH;
                                float liveOuterPalmSdMm = MeasureSignedDistToBreast(extHandsRig.LastOuterPalmWorld, targetPts, targetNrms) * 1000f;
                                float liveInnerPalmSdMm = MeasureSignedDistToBreast(extHandsRig.LastInnerPalmWorld, targetPts, targetNrms) * 1000f;
                                Vector3 outPC = sb.chestBone.InverseTransformPoint(extHandsRig.LastOuterPalmWorld) * 1000f;
                                Vector3 inPC = sb.chestBone.InverseTransformPoint(extHandsRig.LastInnerPalmWorld) * 1000f;
                                Vector3 brMinC = new Vector3(999f, 999f, 999f), brMaxC = new Vector3(-999f, -999f, -999f);
                                for (int k = 0; k < targetPts.Count; k++)
                                {
                                    Vector3 p = sb.chestBone.InverseTransformPoint(targetPts[k]) * 1000f;
                                    brMinC = Vector3.Min(brMinC, p);
                                    brMaxC = Vector3.Max(brMaxC, p);
                                }
                                float worstL = 0f, worstR = 0f, worstDL = 0f, worstDR = 0f;
                                Vector3 worstLPos = Vector3.zero, worstRPos = Vector3.zero;
                                for (int vi2 = 0; vi2 < hv.Length; vi2 += 2)
                                {
                                    bool isLH2 = lMask != null && vi2 < lMask.Length && lMask[vi2];
                                    bool isRH2 = rMask != null && vi2 < rMask.Length && rMask[vi2];
                                    if (!isLH2 && !isRH2) continue;
                                    Vector3 wp2 = hPos + hRot * hv[vi2];
                                    float pen2 = Mathf.Max(0f, -MeasureSignedDistToBreast(wp2, targetPts, targetNrms) * 1000f);
                                    bool isD2 = dMask != null && vi2 < dMask.Length && dMask[vi2];
                                    if (isLH2)
                                    {
                                        if (pen2 > worstL) { worstL = pen2; worstLPos = sb.chestBone.InverseTransformPoint(wp2) * 1000f; }
                                        if (isD2 && pen2 > worstDL) worstDL = pen2;
                                    }
                                    if (isRH2)
                                    {
                                        if (pen2 > worstR) { worstR = pen2; worstRPos = sb.chestBone.InverseTransformPoint(wp2) * 1000f; }
                                        if (isD2 && pen2 > worstDR) worstDR = pen2;
                                    }
                                }
                                Debug.Log(
                                    $"EXT_HAND_AUDIT[{go.name}]: SmrRot={hRot.eulerAngles:F0} " +
                                    $"OuterPalm={extHandsRig.LastOuterPalmWorld:F3} BakedLH={cenLH:F3} (d={Vector3.Distance(extHandsRig.LastOuterPalmWorld, cenLH) * 1000f:F0}mm) " +
                                    $"InnerPalm={extHandsRig.LastInnerPalmWorld:F3} BakedRH={cenRH:F3} (d={Vector3.Distance(extHandsRig.LastInnerPalmWorld, cenRH) * 1000f:F0}mm) " +
                                    $"BreastR_Cen={targetCen:F3} BreastL_MaxX={maxXL * 1000f:F1}mm RHand_MinX={minRHandXChest * 1000f:F1}mm");
                                Debug.Log(
                                    $"EXT_HAND_PEN_DETAIL[{go.name}]: LivePalmSd=({liveOuterPalmSdMm:F1},{liveInnerPalmSdMm:F1})mm vs RigPalmSd=({lastOuterGapMm:F1},{lastInnerGapMm:F1})mm " +
                                    $"OutPalmC=({outPC.x:F0},{outPC.y:F0},{outPC.z:F0}) InPalmC=({inPC.x:F0},{inPC.y:F0},{inPC.z:F0}) " +
                                    $"BreastRBoxX=[{brMinC.x:F0}..{brMaxC.x:F0}] Y=[{brMinC.y:F0}..{brMaxC.y:F0}] Z=[{brMinC.z:F0}..{brMaxC.z:F0}] " +
                                    $"WorstL={worstL:F1}mm(D:{worstDL:F1})@({worstLPos.x:F0},{worstLPos.y:F0},{worstLPos.z:F0}) " +
                                    $"WorstR={worstR:F1}mm(D:{worstDR:F1})@({worstRPos.x:F0},{worstRPos.y:F0},{worstRPos.z:F0})");
                            }
                            if (penTgtCnt > maxPenTargetVerts) maxPenTargetVerts = penTgtCnt;
                            if (penOppCnt > maxPenOppVerts) maxPenOppVerts = penOppCnt;
                            if (frameMinGapL < minGapTargetLHandMm) minGapTargetLHandMm = frameMinGapL;
                            if (frameMinGapR < minGapTargetRHandMm) minGapTargetRHandMm = frameMinGapR;
                            if (frameMinGapOpp < minGapOppHandMm) minGapOppHandMm = frameMinGapOpp;
                        }
                    }
                }
            }
            finally
            {
                if (extHandsRig != null) extHandsRig.Cleanup();
                if (extRigHost != null) UnityEngine.Object.DestroyImmediate(extRigHost);
                if (nipplePlugGo != null) UnityEngine.Object.DestroyImmediate(nipplePlugGo);
                sb.ClearExternalBreastHolds();
                if (gpz != null)
                {
                    gpz.activeSocketMode = CleavageSocketMode.None;
                    gpz.worldPlugTransform = null;
                    gpz.SetExternalTwoHandBreastGrab(false);
                }
                bodySmr.forceMatrixRecalculationPerRender = prevRecalc;
                UnityEngine.Object.DestroyImmediate(tmpMesh);
                UnityEngine.Object.DestroyImmediate(tmpHandsMesh);
                graph.Destroy();
            }

            float avgTipYL = sumTipYL / N;
            float avgTipYR = sumTipYR / N;
            float liftDeltaMm = (isLeft ? (avgTipYL - avgTipYR) : (avgTipYR - avgTipYL)) * 1000f;
            float bounceLmm = (maxTipYL - minTipYL) * 1000f;
            float bounceRmm = (maxTipYR - minTipYR) * 1000f;
            float avgWidthLmm = meshSampleCount > 0 ? (sumWidthL / meshSampleCount) * 1000f : 0f;
            float avgWidthRmm = meshSampleCount > 0 ? (sumWidthR / meshSampleCount) * 1000f : 0f;

            if (nipSamples > 0)
            {
                Vector3 nipAvgW = nipSumW / nipSamples;
                Vector3 nipAvgNrmW = nipNrmSumW.sqrMagnitude > 1e-6f ? nipNrmSumW.normalized : Vector3.forward;
                Vector3 spanMm = (nipMaxW - nipMinW) * 1000f;
                float breastDepthFrontMm = (nipMaxW.z - minChestWallZAtNipW) * 1000f;
                float torsoDepthBackMm = (nipMinW.z - minTorsoBackZAtNipW) * 1000f;
                Debug.Log(
                    $"EXT_NIPPLE_TRAJ[{go.name}]: AvgW=({nipAvgW.x * 1000f:F1},{nipAvgW.y * 1000f:F1},{nipAvgW.z * 1000f:F1})mm " +
                    $"NrmW=({nipAvgNrmW.x:F2},{nipAvgNrmW.y:F2},{nipAvgNrmW.z:F2}) " +
                    $"Z=[{nipMinW.z * 1000f:F1}..{nipMaxW.z * 1000f:F1}]mm (dZ={spanMm.z:F1}mm, fMin={idxMinNipZ}, fMax={idxMaxNipZ}) " +
                    $"SpanXY=({spanMm.x:F1},{spanMm.y:F1})mm ChestWallZ={minChestWallZAtNipW * 1000f:F1}mm " +
                    $"TorsoBackZ={minTorsoBackZAtNipW * 1000f:F1}mm BreastDepth={breastDepthFrontMm:F1}mm TorsoDepthAtBack={torsoDepthBackMm:F1}mm");
            }
            if (nippleMode != CleavageSocketMode.None && gpz != null)
            {
                float backClearMm = minPlugTipZMm - minTorsoBackZAtNipW * 1000f;
                Debug.Log(
                    $"EXT_NIPPLE_PLUG_DIAG[{go.name}]: Side={nippleMode} PlugLen={gpz.nipplePlugLengthMeters * 1000f:F0}mm PlugRad={gpz.nipplePlugRadiusMeters * 1000f:F0}mm " +
                    $"NipZ=[{nipScanMinZ * 1000f:F1}..{nipScanMaxZ * 1000f:F1}]mm Depth=[{minPlugDepthMm:F1}..{maxPlugDepthMm:F1}]mm " +
                    $"MinTipInGpu={minTipInGpuMm:F1}mm MaxExposed={maxExposedMm:F1}mm MaxBaseInGpu={maxBaseInGpuMm:F1}mm " +
                    $"MinBackClear={backClearMm:F1}mm DentFrames={plugDentFrames}/{N} Phase=[{string.Join(",", uSamplesLog)}]");
            }
            Debug.Log(
                $"EXT_GRAB_DIAG: Var={go.name} Side={(isLeft ? "Left" : "Right")} " +
                $"LiftDeltaY={liftDeltaMm:F1}mm (TipY_L={avgTipYL:F3}m TipY_R={avgTipYR:F3}m) " +
                $"Width_L={avgWidthLmm:F1}mm Width_R={avgWidthRmm:F1}mm " +
                $"MaxStrainL={maxStrainL:F3}x MaxStrainR={maxStrainR:F3}x CrossVerts={maxCrossVerts} " +
                $"GPZ_SqA={lastSqL:F3} GPZ_SqB={lastSqR:F3} TouchOther={lastTouchOther} " +
                $"MinTipClear={minTipClearMm:F1}mm PalmGap=({lastOuterGapMm:F1},{lastInnerGapMm:F1})mm " +
                $"FingerGap=({lastFingerGapOuterMm:F1},{lastFingerGapInnerMm:F1})mm FingerJitter={maxFingerJitterDeg:F2}deg ThumbMin=({lastThumbDegOuter:F0},{lastThumbDegInner:F0})deg " +
                $"WristUp=({lastWristUpOuter:F2},{lastWristUpInner:F2}) H2HMin={minHandToHandMm:F1}mm DorsalPen={maxDorsalPenMm:F1}mm " +
                $"PenTgt=(L:{maxPenTargetLHandMm:F1}mm,R:{maxPenTargetRHandMm:F1}mm,v>8mm:{maxPenTargetVerts}) " +
                $"PenOpp=({maxPenOppHandMm:F1}mm/gap:{minGapOppHandMm:F1}mm,v>1mm:{maxPenOppVerts})");

            return "{"
                + $"\"variant\":\"{go.name}\","
                + $"\"side\":\"{(isLeft ? "left" : "right")}\","
                + $"\"lift_delta_mm\":{liftDeltaMm.ToString("F1", CultureInfo.InvariantCulture)},"
                + $"\"bounce_l_mm\":{bounceLmm.ToString("F1", CultureInfo.InvariantCulture)},"
                + $"\"bounce_r_mm\":{bounceRmm.ToString("F1", CultureInfo.InvariantCulture)},"
                + $"\"width_l_mm\":{avgWidthLmm.ToString("F1", CultureInfo.InvariantCulture)},"
                + $"\"width_r_mm\":{avgWidthRmm.ToString("F1", CultureInfo.InvariantCulture)},"
                + $"\"max_strain_l\":{maxStrainL.ToString("F3", CultureInfo.InvariantCulture)},"
                + $"\"max_strain_r\":{maxStrainR.ToString("F3", CultureInfo.InvariantCulture)},"
                + $"\"cross_verts\":{maxCrossVerts},"
                + $"\"gpz_sq_a\":{lastSqL.ToString("F3", CultureInfo.InvariantCulture)},"
                + $"\"gpz_sq_b\":{lastSqR.ToString("F3", CultureInfo.InvariantCulture)},"
                + $"\"gpz_touch_other\":{lastTouchOther}"
                + "}";
        }

        private static string RunVmdDerivedFullInteractionDiagnostic(
            GameObject go,
            AnimationClip clip,
            string label,
            bool isSeiza,
            float liftFollowGain,
            float underLiftMeters = 0.015f,
            float squeezeStrength = 0.70f,
            HandContactMode contactMode = HandContactMode.BreastSurfaceSocketIK)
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
            float[] vertWL = null;
            float[] vertWR = null;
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
                vertWL = new float[bws.Length];
                vertWR = new float[bws.Length];
                var inLeftOnly = new bool[bws.Length];
                for (int vi = 0; vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    float wL = (bLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                               (bLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wR = (bRSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bRSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                               (bRSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bRSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    vertWL[vi] = wL;
                    vertWR[vi] = wR;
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
            int N = Mathf.Clamp(Mathf.RoundToInt(clipLen * 30f), 60, 180);

            var tmpPlugGo = new GameObject("__VmdDiagPlug");
            Transform prevWorldPlug = gpz != null ? gpz.worldPlugTransform : null;
            bool prevSoftTilt = gpz != null && gpz.enableSoftPlugTilt;
            if (gpz != null) { gpz.worldPlugTransform = tmpPlugGo.transform; gpz.enableSoftPlugTilt = false; }

            void ResetRun()
            {
                sb.ResetSimulationState();
                handRig.SetContactModeOverride(contactMode != HandContactMode.BreastSurfaceSocketIK, contactMode);
                handRig.ResetWeightsImmediate(1.0f, 1.0f, squeezeStrength, liftFollowGain, 1.0f, underLiftMeters);
                handRig.SetInteractionTargets(1.0f, 1.0f, squeezeStrength, liftFollowGain, 10f, 1.0f, underLiftMeters, CleavageSocketMode.Normal);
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
            float wBot = -999f, wMid = -999f, wTop = -999f, wBack = 999f;
            if ((isSeiza || contactMode == HandContactMode.LateralArmSqueeze) && gpz != null)
            {
                Vector3 nomBase = meanPos + avgDir * (minProj + 0.008f);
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
            tmpPlugGo.transform.position = plugBaseW;
            tmpPlugGo.transform.rotation = Quaternion.LookRotation(plugAxisW, Vector3.up);

            // Pass 2: Measure L/R TipY, LR_Corr, MaxAcc, Breast Strain, GPZ Dent/Sternum, and exact TipVsCleavTop(PeakUp / Low)!
            ResetRun();
            float[] lTipY = new float[N];
            float[] rTipY = new float[N];
            var lHandPos = new Vector3[N];
            var lElbPos = new Vector3[N];
            Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
            Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform lElb = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform chestTr = anim.GetBoneTransform(HumanBodyBones.Chest);

            float headZMin = float.MaxValue, headZMax = float.MinValue;
            float chestZMin = float.MaxValue, chestZMax = float.MinValue;
            float maxInterOverlapMm = -999f;
            float maxStrain = 1.0f;
            int dentFrames = 0;
            float cleavTopMaxY = float.MinValue, cleavTopMinY = float.MaxValue;
            float centerTopMaxY = float.MinValue, centerTopMinY = float.MaxValue;
            float cleavTopMaxProj = float.MinValue, cleavTopMinProj = float.MaxValue;
            float tipProj = Vector3.Dot(plugTipW - plugBaseW, plugAxisW);
            float minRFToPlugM = float.MaxValue, minLFToPlugM = float.MaxValue;
            float cpuWorst2DGapMm = 999f, gpuWorst2DGapMm = 999f;
            float cpuMidMoundGapSumMm = 0f, cpuFrontMoundGapSumMm = 0f;
            float gpuMidMoundGapSumMm = 0f, gpuFrontMoundGapSumMm = 0f;
            int cleavSampleFrames = 0, maxCpuMidCrossVerts = 0, maxGpuMidCrossVerts = 0;
            Transform rElb = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);

            for (int f = 0; f < N; f++)
            {
                playable.SetTime(((30 + f) * dt) % clipLen);
                graph.Evaluate(0f);
                handRig.StepHandFit(dt);
                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                sb.StepSoftBody(dt);
                if (gpz != null && gpz.LastDentActive) dentFrames++;

                lTipY[f] = sb.breastTipLeft != null ? sb.breastTipLeft.position.y : 0f;
                rTipY[f] = sb.breastTipRight != null ? sb.breastTipRight.position.y : 0f;
                lHandPos[f] = lHand != null ? lHand.position : Vector3.zero;
                lElbPos[f] = lElb != null ? lElb.position : Vector3.zero;
                if (lElb != null && lHand != null && rElb != null && rHand != null)
                {
                    Vector3 pAB = plugTipW - plugBaseW;
                    float pAB2 = Mathf.Max(1e-6f, pAB.sqrMagnitude);
                    for (int s = 0; s <= 12; s++)
                    {
                        float t = s / 12f;
                        Vector3 pR = Vector3.Lerp(rElb.position, rHand.position, t);
                        Vector3 qR = plugBaseW + pAB * Mathf.Clamp01(Vector3.Dot(pR - plugBaseW, pAB) / pAB2);
                        minRFToPlugM = Mathf.Min(minRFToPlugM, Vector3.Distance(pR, qR));
                        Vector3 pL = Vector3.Lerp(lElb.position, lHand.position, t);
                        Vector3 qL = plugBaseW + pAB * Mathf.Clamp01(Vector3.Dot(pL - plugBaseW, pAB) / pAB2);
                        minLFToPlugM = Mathf.Min(minLFToPlugM, Vector3.Distance(pL, qL));
                    }
                }
                if (head != null)
                {
                    headZMin = Mathf.Min(headZMin, head.position.z);
                    headZMax = Mathf.Max(headZMax, head.position.z);
                }
                if (chestTr != null)
                {
                    chestZMin = Mathf.Min(chestZMin, chestTr.position.z);
                    chestZMax = Mathf.Max(chestZMax, chestTr.position.z);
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

                    // 2D (y, z) slice-by-slice inner-cleavage gap & anti-penetration profiler across ALL frames (CPU BakeMesh + GPU post-GPZ_Dent!)
                    if (chestTr != null && vertWL != null && vertWR != null)
                    {
                        const int NY = 18, NZ = 18;
                        const float y0 = -0.11f, dy = 0.012f;
                        const float z0 = 0.085f, dz = 0.012f;
                        float[,] cpuL = new float[NY, NZ], cpuR = new float[NY, NZ];
                        float[,] gpuL = new float[NY, NZ], gpuR = new float[NY, NZ];
                        for (int iy = 0; iy < NY; iy++)
                            for (int iz = 0; iz < NZ; iz++)
                            {
                                cpuL[iy, iz] = -999f; cpuR[iy, iz] = 999f;
                                gpuL[iy, iz] = -999f; gpuR[iy, iz] = 999f;
                            }

                        var norms = tmpMesh.normals;
                        bool hasNorms = norms != null && norms.Length == verts.Length;
                        bool dentOn = gpz != null && gpz.enableCleavageDent && gpz.LastDentActive;
                        float sizeScD = Mathf.Clamp(sb.rigTuning.collisionRadius / 0.068f, 0.85f, 1.35f);
                        bool isArmHugDiag = contactMode == HandContactMode.ForearmCradleHug || contactMode == HandContactMode.LateralArmSqueeze;
                        float dentR = gpz != null ? (isArmHugDiag ? gpz.armNormalDentRadiusMeters : gpz.normalDentRadiusMeters) * sizeScD : 0.042f;
                        float dentKBase = gpz != null ? (isArmHugDiag ? gpz.armNormalDentDepthMeters : gpz.normalDentDepthMeters) * sizeScD : 0.022f;
                        float dentSink = gpz != null ? gpz.dentSinkMeters : 0.004f;
                        float dentShape = gpz != null ? gpz.dentShape : 1.5f;
                        float dentInside = gpz != null ? gpz.dentInside : 0.65f;
                        float dentFade = (gpz != null && gpz.dentFadeInMeters > 0f) ? Mathf.Clamp01(gpz.LastDentDepthMeters / gpz.dentFadeInMeters) : 1f;
                        Vector3 dentAW = plugTipW;
                        Vector3 dentABW = -plugAxisW * (gpz != null ? gpz.dentSegmentMeters : 0.135f);
                        float invAB2 = 1f / Mathf.Max(1e-8f, dentABW.sqrMagnitude);

                        int cpuCross = 0, gpuCross = 0;
                        for (int k = 0; k < breastVerts.Count; k++)
                        {
                            int vi = breastVerts[k];
                            float wL = vertWL[vi], wR = vertWR[vi];
                            bool isL = wL >= 0.45f && wR < 0.05f;
                            bool isR = wR >= 0.45f && wL < 0.05f;
                            if (!isL && !isR) continue;

                            Vector3 wp = l2w.MultiplyPoint3x4(verts[vi]);
                            Vector3 cp = chestTr.InverseTransformPoint(wp);
                            if (Mathf.Abs(cp.x) > 0.065f) continue;

                            Vector3 wpGpu = wp;
                            if (dentOn && hasNorms)
                            {
                                Vector3 nW = l2w.MultiplyVector(norms[vi]).normalized;
                                float tCap = Mathf.Clamp01(Vector3.Dot(wp - dentAW, dentABW) * invAB2);
                                Vector3 dVec = wp - (dentAW + dentABW * tCap + nW * dentSink);
                                float dist = dVec.magnitude;
                                if (dist < dentR)
                                {
                                    float u = Mathf.Clamp01(1f - dist / dentR);
                                    float sm = u * u * (3f - 2f * u);
                                    float fall = Mathf.Pow(sm, dentShape);
                                    float ins = Mathf.Lerp(dentInside, 1f, Mathf.Clamp01(Vector3.Dot(nW, dVec) / Mathf.Max(dist, 1e-6f)));
                                    float mask = Mathf.Clamp01(((wL + wR) - 0.08f) / 0.32f) * dentFade;
                                    wpGpu = wp - nW * (fall * ins * mask * dentKBase);
                                }
                            }
                            Vector3 cpGpu = dentOn ? chestTr.InverseTransformPoint(wpGpu) : cp;

                            if (cp.z >= 0.115f)
                            {
                                if (isL && cp.x > 0.0005f) cpuCross++;
                                if (isR && cp.x < -0.0005f) cpuCross++;
                            }
                            if (cpGpu.z >= 0.115f)
                            {
                                if (isL && cpGpu.x > 0.0005f) gpuCross++;
                                if (isR && cpGpu.x < -0.0005f) gpuCross++;
                            }

                            int iyC = Mathf.FloorToInt((cp.y - y0) / dy);
                            int izC = Mathf.FloorToInt((cp.z - z0) / dz);
                            if (iyC >= 0 && iyC < NY && izC >= 0 && izC < NZ)
                            {
                                if (isL && cp.x > cpuL[iyC, izC]) cpuL[iyC, izC] = cp.x;
                                if (isR && cp.x < cpuR[iyC, izC]) cpuR[iyC, izC] = cp.x;
                            }
                            int iyG = Mathf.FloorToInt((cpGpu.y - y0) / dy);
                            int izG = Mathf.FloorToInt((cpGpu.z - z0) / dz);
                            if (iyG >= 0 && iyG < NY && izG >= 0 && izG < NZ)
                            {
                                if (isL && cpGpu.x > gpuL[iyG, izG]) gpuL[iyG, izG] = cpGpu.x;
                                if (isR && cpGpu.x < gpuR[iyG, izG]) gpuR[iyG, izG] = cpGpu.x;
                            }
                        }

                        if (cpuCross > maxCpuMidCrossVerts) maxCpuMidCrossVerts = cpuCross;
                        if (gpuCross > maxGpuMidCrossVerts) maxGpuMidCrossVerts = gpuCross;

                        float fCpuMidMin = 999f, fCpuFrontMin = 999f, fGpuMidMin = 999f, fGpuFrontMin = 999f, fGpuUpperMin = 999f;
                        int fGpuAdhereBins = 0, fGpuOverlapBins = 0;
                        float mndYChest = chestTr.InverseTransformPoint(handRig.LastBreastMoundCenterWorldL).y;
                        for (int iy = 0; iy < NY; iy++)
                        {
                            float binY = y0 + (iy + 0.5f) * dy;
                            for (int iz = 0; iz < NZ; iz++)
                            {
                                float binZ = z0 + (iz + 0.5f) * dz;
                                if (cpuL[iy, iz] > -900f && cpuR[iy, iz] < 900f)
                                {
                                    float gMm = (cpuR[iy, iz] - cpuL[iy, iz]) * 1000f;
                                    if (binZ >= 0.100f && gMm < cpuWorst2DGapMm) cpuWorst2DGapMm = gMm;
                                    if (binZ >= 0.115f && binZ < 0.150f && gMm < fCpuMidMin) fCpuMidMin = gMm;
                                    if (binZ >= 0.145f && gMm < fCpuFrontMin) fCpuFrontMin = gMm;
                                }
                                if (gpuL[iy, iz] > -900f && gpuR[iy, iz] < 900f)
                                {
                                    float gMm = (gpuR[iy, iz] - gpuL[iy, iz]) * 1000f;
                                    if (binZ >= 0.100f && gMm < gpuWorst2DGapMm) gpuWorst2DGapMm = gMm;
                                    if (binZ >= 0.115f && binZ < 0.150f && gMm < fGpuMidMin) fGpuMidMin = gMm;
                                    if (binZ >= 0.145f && gMm < fGpuFrontMin) fGpuFrontMin = gMm;
                                    if (binY >= mndYChest + 0.015f && gMm < fGpuUpperMin) fGpuUpperMin = gMm;
                                    if (binZ >= 0.115f)
                                    {
                                        if (gMm >= -0.3f && gMm <= 4.5f) fGpuAdhereBins++;
                                        if (gMm < -0.5f) fGpuOverlapBins++;
                                    }
                                }
                            }
                        }
                        if (f == 10)
                        {
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "CLEAV_SLICE_F10[{0}]: GpuAdhereBins={1} GpuFrontOverlapBins={2} GpuUpperMin={3:+0.0;-0.0}mm GpuMidMin={4:+0.0;-0.0}mm GpuFrontMin={5:+0.0;-0.0}mm",
                                go.name, fGpuAdhereBins, fGpuOverlapBins, fGpuUpperMin, fGpuMidMin, fGpuFrontMin));
                        }
                        if (fCpuMidMin < 900f && fGpuMidMin < 900f)
                        {
                            cpuMidMoundGapSumMm += fCpuMidMin;
                            cpuFrontMoundGapSumMm += (fCpuFrontMin < 900f ? fCpuFrontMin : fCpuMidMin);
                            gpuMidMoundGapSumMm += fGpuMidMin;
                            gpuFrontMoundGapSumMm += (fGpuFrontMin < 900f ? fGpuFrontMin : fGpuMidMin);
                            cleavSampleFrames++;
                        }
                    }

                    // Detailed arm-to-breast geometry profiler on f==0 and f==10 (Chest space)
                    if ((f == 0 || f == 10) && chestTr != null && lElb != null && lHand != null && rElb != null && rHand != null)
                    {
                        Transform lUA = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                        Transform rUA = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                        Vector3 chLUA = lUA != null ? chestTr.InverseTransformPoint(lUA.position) : Vector3.zero;
                        Vector3 chLEl2 = chestTr.InverseTransformPoint(lElb.position);
                        Vector3 chLHd2 = chestTr.InverseTransformPoint(lHand.position);
                        Vector3 chRUA = rUA != null ? chestTr.InverseTransformPoint(rUA.position) : Vector3.zero;
                        Vector3 chREl2 = chestTr.InverseTransformPoint(rElb.position);
                        Vector3 chRHd2 = chestTr.InverseTransformPoint(rHand.position);
                        float bLOutX = 999f, bLMinY = 999f, bLMaxZ = -999f;
                        float uaMinD = 999f, faMinD = 999f;
                        int uaPen = 0, faPen = 0;
                        Vector3 uaAB = lUA != null ? (lElb.position - lUA.position) : Vector3.forward;
                        float uaAB2 = Mathf.Max(1e-6f, uaAB.sqrMagnitude);
                        Vector3 faAB = lHand.position - lElb.position;
                        float faAB2 = Mathf.Max(1e-6f, faAB.sqrMagnitude);
                        for (int k = 0; k < breastVerts.Count; k++)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(verts[breastVerts[k]]);
                            Vector3 cp = chestTr.InverseTransformPoint(wp);
                            if (cp.x < 0f)
                            {
                                if (cp.x < bLOutX) bLOutX = cp.x;
                                if (cp.y < bLMinY) bLMinY = cp.y;
                                if (cp.z > bLMaxZ) bLMaxZ = cp.z;
                                if (lUA != null)
                                {
                                    Vector3 qU = lUA.position + uaAB * Mathf.Clamp01(Vector3.Dot(wp - lUA.position, uaAB) / uaAB2);
                                    float dU = Vector3.Distance(wp, qU);
                                    if (dU < uaMinD) uaMinD = dU;
                                    if (dU < 0.025f) uaPen++;
                                }
                                Vector3 qF = lElb.position + faAB * Mathf.Clamp01(Vector3.Dot(wp - lElb.position, faAB) / faAB2);
                                float dF = Vector3.Distance(wp, qF);
                                if (dF < faMinD) faMinD = dF;
                                if (dF < 0.020f) faPen++;
                            }
                        }
                        Vector3 bLTipC2 = sb.breastTipLeft != null ? chestTr.InverseTransformPoint(sb.breastTipLeft.position) : Vector3.zero;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ARM_GEOM_DIAG[{0} f={1}]: LUA=({2:F3},{3:F3},{4:F3}) LEl=({5:F3},{6:F3},{7:F3}) LHd=({8:F3},{9:F3},{10:F3}) | RUA=({11:F3},{12:F3},{13:F3}) REl=({14:F3},{15:F3},{16:F3}) RHd=({17:F3},{18:F3},{19:F3}) | BL(OutX={20:F3},MinY={21:F3},MaxZ={22:F3},Tip=({23:F3},{24:F3},{25:F3})) | UAMin={26:F1}mm(pen={27}) FAMin={28:F1}mm(pen={29})",
                            go.name, f, chLUA.x, chLUA.y, chLUA.z, chLEl2.x, chLEl2.y, chLEl2.z, chLHd2.x, chLHd2.y, chLHd2.z,
                            chRUA.x, chRUA.y, chRUA.z, chREl2.x, chREl2.y, chREl2.z, chRHd2.x, chRHd2.y, chRHd2.z,
                            bLOutX, bLMinY, bLMaxZ, bLTipC2.x, bLTipC2.y, bLTipC2.z, uaMinD * 1000f, uaPen, faMinD * 1000f, faPen));
                    }

                    // Detailed GPU_Squish + Arm-to-Elbow diagnostic on mid-cycle frame (f == 10) for ForearmCradleHug
                    if (f == 10 && contactMode == HandContactMode.ForearmCradleHug && gpz != null && chestTr != null)
                    {
                        Vector3 cL = handRig.LastBreastMoundCenterWorldL;
                        Vector3 pL = handRig.LastForearmContactWorldL;
                        Vector3 dL = -handRig.LastForearmPressNormalWorldL.normalized;
                        float sizeSc = Mathf.Clamp(sb.rigTuning.collisionRadius / 0.068f, 0.85f, 1.35f);
                        float stopPlaneL = Mathf.Clamp(Vector3.Dot(pL - cL, dL), 0.012f, 0.26f);
                        float sqMaxL = gpz.EffectiveArmSquishMaxMeters * sizeSc;
                        float sqPlateL = gpz.armPlateRadiusMeters * sizeSc;
                        float maxOverMm = -999f, tipMaxOverMm = -999f, tipMaxZ = -999f;
                        int craterCutVerts = 0, affectedTipVerts = 0;
                        Vector3 worstVertCh = Vector3.zero, tipVertCh = Vector3.zero;
                        // Find left breast frontmost tip vertex Z
                        for (int k = 0; k < breastVerts.Count; k++)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(verts[breastVerts[k]]);
                            Vector3 cp = chestTr.InverseTransformPoint(wp);
                            if (cp.x < 0f && cp.z > tipMaxZ) { tipMaxZ = cp.z; tipVertCh = cp; }
                        }
                        for (int k = 0; k < breastVerts.Count; k++)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(verts[breastVerts[k]]);
                            Vector3 cp = chestTr.InverseTransformPoint(wp);
                            if (cp.x >= 0f) continue;
                            Vector3 v = wp - cL;
                            float dd = Vector3.Dot(v, dL);
                            Vector3 lat = v - dL * dd;
                            float rr = lat.magnitude;
                            float over = dd - stopPlaneL;
                            if (rr < sqPlateL && over > -gpz.armSquishFalloffMeters * sizeSc)
                            {
                                if (over * 1000f > maxOverMm) { maxOverMm = over * 1000f; worstVertCh = cp; }
                                if (over > sqMaxL) craterCutVerts++;
                                if (Vector3.Distance(cp, tipVertCh) < 0.045f && over > 0f)
                                {
                                    affectedTipVerts++;
                                    tipMaxOverMm = Mathf.Max(tipMaxOverMm, over * 1000f);
                                }
                            }
                        }
                        Transform lUA = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                        Transform rUA = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                        Transform rLA = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                        Transform rHd = anim.GetBoneTransform(HumanBodyBones.RightHand);
                        Transform lIdxD = anim.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
                        Transform lMidD = anim.GetBoneTransform(HumanBodyBones.LeftMiddleDistal);
                        Transform lRngD = anim.GetBoneTransform(HumanBodyBones.LeftRingDistal);
                        Transform lLitD = anim.GetBoneTransform(HumanBodyBones.LeftLittleDistal);
                        Transform rMidD = anim.GetBoneTransform(HumanBodyBones.RightMiddleDistal);
                        Vector3 chLEl = chestTr.InverseTransformPoint(lElb.position);
                        Vector3 chLHd = chestTr.InverseTransformPoint(lHand.position);
                        Vector3 chREl = chestTr.InverseTransformPoint(rLA.position);
                        Vector3 chRHd = chestTr.InverseTransformPoint(rHd.position);
                        Vector3 chBotL = chestTr.InverseTransformPoint(handRig.LastBreastBottomWorldL);
                        Vector3 chMndL = chestTr.InverseTransformPoint(cL);
                        Vector3 chDL = chestTr.InverseTransformDirection(dL);
                        // Check forearm vs opposite upper-arm & opposite elbow distances
                        float dLF_RUA = 99f, dRF_LUA = 99f;
                        for (int s = 0; s <= 10; s++)
                        {
                            float t = s / 10f;
                            Vector3 pLF = Vector3.Lerp(lElb.position, lHand.position, t);
                            Vector3 abR = rLA.position - rUA.position;
                            Vector3 qR = rUA.position + abR * Mathf.Clamp01(Vector3.Dot(pLF - rUA.position, abR) / Mathf.Max(1e-6f, abR.sqrMagnitude));
                            dLF_RUA = Mathf.Min(dLF_RUA, Vector3.Distance(pLF, qR));

                            Vector3 pRF = Vector3.Lerp(rLA.position, rHd.position, t);
                            Vector3 abL = lElb.position - lUA.position;
                            Vector3 qL = lUA.position + abL * Mathf.Clamp01(Vector3.Dot(pRF - lUA.position, abL) / Mathf.Max(1e-6f, abL.sqrMagnitude));
                            dRF_LUA = Mathf.Min(dRF_LUA, Vector3.Distance(pRF, qL));
                        }
                        float dLF_RElb = Vector3.Distance(lHand.position, rLA.position);
                        float dRF_LElb = Vector3.Distance(rHd.position, lElb.position);
                        float lPalmToRElb = Vector3.Distance(handRig.GetLeftPalmWorldPosition(), rLA.position) * 100f;
                        float rPalmToLElb = Vector3.Distance(handRig.GetRightPalmWorldPosition(), lElb.position) * 100f;
                        float rTipToLElb = rMidD != null ? Vector3.Distance(rMidD.position, lElb.position) * 100f : -1f;
                        float lTipToRElb = lMidD != null ? Vector3.Distance(lMidD.position, rLA.position) * 100f : -1f;
                        float lIdxToRElb = lIdxD != null ? Vector3.Distance(lIdxD.position, rLA.position) * 100f : -1f;
                        float lRngToRElb = lRngD != null ? Vector3.Distance(lRngD.position, rLA.position) * 100f : -1f;
                        float lLitToRElb = lLitD != null ? Vector3.Distance(lLitD.position, rLA.position) * 100f : -1f;
                        // Measure exact baked elbow skin distance for BOTH hands (Left->RightElbow AND Right->LeftElbow)!
                        float minPalmToRElbSkinMm = 999f, minIdxToRElbSkinMm = 999f, minMidToRElbSkinMm = 999f;
                        float minPalmToLElbSkinMm = 999f, minMidToLElbSkinMm = 999f;
                        Vector3 lPalmW = handRig.GetLeftPalmWorldPosition();
                        Vector3 lIdxW  = lIdxD != null ? lIdxD.position : lPalmW;
                        Vector3 lMidW  = lMidD != null ? lMidD.position : lPalmW;
                        Vector3 rPalmW = handRig.GetRightPalmWorldPosition();
                        Vector3 rMidW  = rMidD != null ? rMidD.position : rPalmW;
                        for (int vi = 0; vi < verts.Length; vi += 2)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(verts[vi]);
                            if ((wp - rLA.position).sqrMagnitude <= 0.055f * 0.055f)
                            {
                                float dp = Vector3.Distance(wp, lPalmW) * 1000f;
                                if (dp < minPalmToRElbSkinMm) minPalmToRElbSkinMm = dp;
                                float di = Vector3.Distance(wp, lIdxW) * 1000f;
                                if (di < minIdxToRElbSkinMm) minIdxToRElbSkinMm = di;
                                float dm = Vector3.Distance(wp, lMidW) * 1000f;
                                if (dm < minMidToRElbSkinMm) minMidToRElbSkinMm = dm;
                            }
                            if ((wp - lElb.position).sqrMagnitude <= 0.055f * 0.055f)
                            {
                                float dpR = Vector3.Distance(wp, rPalmW) * 1000f;
                                if (dpR < minPalmToLElbSkinMm) minPalmToLElbSkinMm = dpR;
                                float dmR = Vector3.Distance(wp, rMidW) * 1000f;
                                if (dmR < minMidToLElbSkinMm) minMidToLElbSkinMm = dmR;
                            }
                        }
                        // Measure exact forearm-into-breast penetration & breast vertices hanging BELOW Right Forearm!
                        float rfMinBreastDistM = 999f, lfMinBreastDistM = 999f;
                        int belowRFVerts = 0, deepClipRFVerts = 0;
                        Vector3 rfAB = rHd.position - rLA.position;
                        float rfAB2 = Mathf.Max(1e-6f, rfAB.sqrMagnitude);
                        Vector3 lfAB = lHand.position - lElb.position;
                        float lfAB2 = Mathf.Max(1e-6f, lfAB.sqrMagnitude);
                        for (int k = 0; k < breastVerts.Count; k++)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(verts[breastVerts[k]]);
                            Vector3 qR = rLA.position + rfAB * Mathf.Clamp01(Vector3.Dot(wp - rLA.position, rfAB) / rfAB2);
                            float dR = Vector3.Distance(wp, qR);
                            if (dR < rfMinBreastDistM) rfMinBreastDistM = dR;
                            if (dR < 0.015f) deepClipRFVerts++;
                            if (wp.y < qR.y - 0.005f && Mathf.Abs(wp.x - qR.x) < 0.025f && Mathf.Abs(wp.z - qR.z) < 0.030f) belowRFVerts++;
                            Vector3 qL = lElb.position + lfAB * Mathf.Clamp01(Vector3.Dot(wp - lElb.position, lfAB) / lfAB2);
                            float dL2 = Vector3.Distance(wp, qL);
                            if (dL2 < lfMinBreastDistM) lfMinBreastDistM = dL2;
                        }
                        float rfPenMm = (0.020f - rfMinBreastDistM) * 1000f;
                        float lfPenMm = (0.020f - lfMinBreastDistM) * 1000f;
                        // Measure ACTUAL baked-mesh Left-vs-Right inner breast skin gap (in Chest X)!
                        // Positive gap = air gap between inner cleavage surfaces; negative = inter-breast skin overlap!
                        float maxLeftSkinX = -999f, minRightSkinX = 999f;
                        var bBonesAll = bodySmr.bones;
                        var bwsAll = bodySmr.sharedMesh.boneWeights;
                        var lSetC = new HashSet<int>(); var rSetC = new HashSet<int>();
                        var tLC = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                        var tRC = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                        for (int bi = 0; bi < bBonesAll.Length; bi++)
                        {
                            if (bBonesAll[bi] == null) continue;
                            if (tLC.Contains(bBonesAll[bi])) lSetC.Add(bi);
                            if (tRC.Contains(bBonesAll[bi])) rSetC.Add(bi);
                        }
                        for (int k = 0; k < breastVerts.Count; k++)
                        {
                            int vi = breastVerts[k];
                            var bw = bwsAll[vi];
                            float wL = (lSetC.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (lSetC.Contains(bw.boneIndex1) ? bw.weight1 : 0f) + (lSetC.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (lSetC.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            float wR = (rSetC.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (rSetC.Contains(bw.boneIndex1) ? bw.weight1 : 0f) + (rSetC.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (rSetC.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            Vector3 cp = chestTr.InverseTransformPoint(l2w.MultiplyPoint3x4(verts[vi]));
                            if (cp.z < 0.085f) continue; // front cleavage dome only (exclude flat sternum wall)
                            if (wL >= 0.45f && wR < 0.05f) { if (cp.x > maxLeftSkinX) maxLeftSkinX = cp.x; }
                            if (wR >= 0.45f && wL < 0.05f) { if (cp.x < minRightSkinX) minRightSkinX = cp.x; }
                        }
                        float cleavSkinGapMm = (minRightSkinX - maxLeftSkinX) * 1000f;
                        Vector3 bLPosC = chestTr.InverseTransformPoint(sb.breastLeft.position);
                        Vector3 bRPosC = chestTr.InverseTransformPoint(sb.breastRight.position);
                        Vector3 bLTipC = sb.breastTipLeft != null ? chestTr.InverseTransformPoint(sb.breastTipLeft.position) : bLPosC;
                        Vector3 bRTipC = sb.breastTipRight != null ? chestTr.InverseTransformPoint(sb.breastTipRight.position) : bRPosC;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ARM_BREAST_DIAG[{0}]: RF_Pen={1:+0.0;-0.0}mm(deepVerts={2},belowRF={3}) | LF_Pen={4:+0.0;-0.0}mm | RElbSkinGap(Palm={5:F1},Idx={6:F1},Mid={7:F1}mm) | LElbSkinGap(Palm={8:F1},Mid={9:F1}mm) | CleavSkinGap={10:+0.0;-0.0}mm(LmaxX={11:F3},RminX={12:F3}) TipX(L={13:F3},R={14:F3})",
                            go.name, rfPenMm, deepClipRFVerts, belowRFVerts, lfPenMm, minPalmToRElbSkinMm, minIdxToRElbSkinMm, minMidToRElbSkinMm, minPalmToLElbSkinMm, minMidToLElbSkinMm, cleavSkinGapMm, maxLeftSkinX, minRightSkinX, bLTipC.x, bRTipC.x));
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ARMHUG_DEEP_DIAG[{0}]: TipCh=({1:F3},{2:F3},{3:F3}) BotL=({4:F3},{5:F3},{6:F3}) MndL=({7:F3},{8:F3},{9:F3}) DirL=({10:F2},{11:F2},{12:F2}) | SqMaxOver={13:F1}mm(limit={14:F1}mm) CraterVerts={15} TipHitVerts={16}(max={17:F1}mm) BreastScale=({18:F2},{19:F2},{20:F2}) | LEl=({21:F3},{22:F3},{23:F3}) LHd=({24:F3},{25:F3},{26:F3}) REl=({27:F3},{28:F3},{29:F3}) RHd=({30:F3},{31:F3},{32:F3}) | dLF_RUA={33:F1}cm dRF_LUA={34:F1}cm WrToElb(L={35:F1},R={36:F1}cm) PalmToElb(L={37:F1},R={38:F1}cm) MidTipToElb(L={39:F1},R={40:F1}cm) LFingersToRElb(I={41:F1},M={39:F1},R={42:F1},L={43:F1}cm) RElbSkinGap(Palm={44:F1}mm,Mid={45:F1}mm)",
                            go.name,
                            tipVertCh.x, tipVertCh.y, tipVertCh.z,
                            chBotL.x, chBotL.y, chBotL.z,
                            chMndL.x, chMndL.y, chMndL.z,
                            chDL.x, chDL.y, chDL.z,
                            maxOverMm, sqMaxL * 1000f, craterCutVerts, affectedTipVerts, tipMaxOverMm,
                            sb.breastLeft.localScale.x, sb.breastLeft.localScale.y, sb.breastLeft.localScale.z,
                            chLEl.x, chLEl.y, chLEl.z, chLHd.x, chLHd.y, chLHd.z,
                            chREl.x, chREl.y, chREl.z, chRHd.x, chRHd.y, chRHd.z,
                            dLF_RUA * 100f, dRF_LUA * 100f, dLF_RElb * 100f, dRF_LElb * 100f, lPalmToRElb, rPalmToLElb, lTipToRElb, rTipToLElb, lIdxToRElb, lRngToRElb, lLitToRElb, minPalmToRElbSkinMm, minMidToRElbSkinMm));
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
            float lastArmClearL = handRig.LastForearmClearanceMmL;
            float lastArmClearR = handRig.LastForearmClearanceMmR;
            float lastRHToLElbCm = handRig.LastRightHandToLeftElbowCm;
            float lastLHToRElbCm = handRig.LastLeftHandToRightElbowCm;
            float lastForearmSepCm = handRig.LastForearmSeparationCm;
            int lastTouchPts = gpz != null ? gpz.LastActiveSelfTouchCount : 0;
            float lastSqL = gpz != null ? gpz.LastSquishDistL : 1f;
            float lastSqR = gpz != null ? gpz.LastSquishDistR : 1f;
            handRig.ClearContactModeOverride();
            if (gpz != null) { gpz.worldPlugTransform = prevWorldPlug; gpz.enableSoftPlugTilt = prevSoftTilt; }
            UnityEngine.Object.DestroyImmediate(tmpPlugGo);
            UnityEngine.Object.DestroyImmediate(tmpMesh);
            graph.Destroy();

            float headZCm = (headZMax - headZMin) * 100f;
            float chestZCm = (chestZMax > chestZMin) ? (chestZMax - chestZMin) * 100f : 0f;
            float tiltFwdDeg = Mathf.Asin(Mathf.Clamp(plugAxisW.z, -1f, 1f)) * Mathf.Rad2Deg;
            float cosT = Mathf.Max(0.35f, Mathf.Sqrt(Mathf.Max(0f, 1f - plugAxisW.z * plugAxisW.z)));
            float effRad = plugRad / cosT;
            float backBaseInCm = wBack < 900f ? (wBack - (plugBaseW.z + plugRad)) * 100f : 0f;
            float botStPenCm = wBot > -900f ? (wBot - (plugBaseW.z + plugAxisW.z * (plugLen * 0.15f) - effRad)) * 100f : 0f;
            float midStPenCm = wMid > -900f ? (wMid - (plugBaseW.z + plugAxisW.z * (plugLen * 0.55f) - effRad)) * 100f : 0f;
            float topStPenCm = wTop > -900f ? (wTop - (plugBaseW.z + plugAxisW.z * (plugLen * 0.88f) - effRad)) * 100f : 0f;
            float tipVsTopPeakYCm = (plugTipW.y - cleavTopMaxY) * 100f;
            float tipVsCenterPeakCm = (plugTipW.y - centerTopMaxY) * 100f;
            float tipVsTopLowYCm  = (plugTipW.y - cleavTopMinY) * 100f;
            if (contactMode == HandContactMode.ForearmCradleHug)
            {
                float armSkinRad = 0.020f; // Milltina forearm skin radius (~2.0cm)
                float rfGapMm = (minRFToPlugM - (armSkinRad + plugRad)) * 1000f;
                float lfGapMm = (minLFToPlugM - (armSkinRad + plugRad)) * 1000f;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ARM_PLUG_DIAG[{0}]: MinRFToPlug={1:F2}cm (SkinGap={2:+0.0;-0.0}mm) | MinLFToPlug={3:F2}cm (SkinGap={4:+0.0;-0.0}mm) | PlugRad={5:F1}mm PlugBaseY={6:F3}m",
                    go.name, minRFToPlugM * 100f, rfGapMm, minLFToPlugM * 100f, lfGapMm, plugRad * 1000f, plugBaseW.y));
            }
            if (cleavSampleFrames > 0)
            {
                float cMidAvg = cpuMidMoundGapSumMm / cleavSampleFrames;
                float cFrtAvg = cpuFrontMoundGapSumMm / cleavSampleFrames;
                float gMidAvg = gpuMidMoundGapSumMm / cleavSampleFrames;
                float gFrtAvg = gpuFrontMoundGapSumMm / cleavSampleFrames;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "CLEAV_2D_DIAG[{0}]: CPU_2D(WorstMin={1:+0.0;-0.0}mm, MidZAvg={2:+0.0;-0.0}mm, FrontZAvg={3:+0.0;-0.0}mm, CrossVerts={4}) | GPU_PostDent_2D(WorstMin={5:+0.0;-0.0}mm, MidZAvg={6:+0.0;-0.0}mm, FrontZAvg={7:+0.0;-0.0}mm, CrossVerts={8})",
                    go.name, cpuWorst2DGapMm, cMidAvg, cFrtAvg, maxCpuMidCrossVerts, gpuWorst2DGapMm, gMidAvg, gFrtAvg, maxGpuMidCrossVerts));
            }
            float tipVsTopPeakAxCm = (tipProj - cleavTopMaxProj) * 100f;
            string armTag = contactMode == HandContactMode.ForearmCradleHug
                ? string.Format(CultureInfo.InvariantCulture, " FoldArm(RH->LElb={0:F1}cm,LH->RElb={1:F1}cm,Sep={2:F1}cm,UnderIndent={3:+0.0;-0.0}/{4:+0.0;-0.0}mm,Touch={5},SqDist={6:F2}/{7:F2})", lastRHToLElbCm, lastLHToRElbCm, lastForearmSepCm, lastArmClearL, lastArmClearR, lastTouchPts, lastSqL, lastSqR)
                : "";
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "VMD_DERIVED_DIAG[{0} {1}]: LTipY={2:F2}cm RTipY={3:F2}cm LR_Corr={4:+0.00;-0.00} TipVsTopY(Peak={5:+0.0;-0.0},Ctr={6:+0.0;-0.0},Low={7:+0.0;-0.0}cm) TipVsAx={8:+0.0;-0.0}cm Strain={9:F2}x InterOvl={10:+0.0;-0.0}mm Dent={11}/{12} TiltFwd={13:+0.0;-0.0}deg BackIn={14:+0.0;-0.0}cm StPen(B/M/T)={15:+0.0;-0.0}/{16:+0.0;-0.0}/{17:+0.0;-0.0}cm ChestZ={18:F1}cm HeadZ={19:F1}cm MaxAcc(El={20:F1},Hand={21:F1},TipY={22:F1}mm){23}",
                go.name, label, lRangeCm, rRangeCm, lrCorr, tipVsTopPeakYCm, tipVsCenterPeakCm, tipVsTopLowYCm, tipVsTopPeakAxCm, maxStrain, maxInterOverlapMm, dentFrames, N, tiltFwdDeg, backBaseInCm, botStPenCm, midStPenCm, topStPenCm, chestZCm, headZCm, maxElAcc, maxHdAcc, maxTipAcc, armTag));

            return string.Format(CultureInfo.InvariantCulture,
                "{{\"variant\":\"{0}\",\"clip\":\"{1}\",\"l_tip_y_cm\":{2:F2},\"r_tip_y_cm\":{3:F2},\"lr_corr\":{4:F2},\"tip_vs_top_peak_cm\":{5:F2},\"tip_vs_center_cm\":{6:F2},\"strain\":{7:F2},\"inter_overlap_mm\":{8:F2},\"dent_frames\":{9},\"eval_frames\":{10},\"tilt_fwd_deg\":{11:F1},\"back_base_in_cm\":{12:F2},\"top_st_pen_cm\":{13:F2},\"head_z_cm\":{14:F2},\"max_tip_acc_mm\":{15:F2}",
                go.name, label, lRangeCm, rRangeCm, lrCorr, tipVsTopPeakYCm, tipVsCenterPeakCm, maxStrain, maxInterOverlapMm, dentFrames, N, tiltFwdDeg, backBaseInCm, topStPenCm, headZCm, maxTipAcc) + "}";
        }

        /// <summary>
        /// Reusable batchmode tool: mirrors any Unity Humanoid AnimationClip across the sagittal (X=0) plane,
        /// swapping Left/Right muscle &amp; IK-goal curves, negating center lateral/twist/turn/tilt muscles and RootT.x,
        /// reflecting RootQ / FootQ / HandQ, and quantitatively verifying world-space bone mirror accuracy (mm)
        /// under both FootIK=false and FootIK=true against the source clip on Milltina.
        /// </summary>
        public static void MirrorHumanoidClipBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string srcClipPath  = GetArg(args, "-sourceClip", "Assets/GameCharacters/Common/Motions/VMD_Socket_Kneel_Derived/VMD_Kneel_Socket_HandsBehindHead.anim");
                string outputFolder = GetArg(args, "-outputFolder", "Assets/GameCharacters/Common/Motions/VMD_Socket_Kneel_Derived_Mirrored");
                string clipName     = GetArg(args, "-clipName", "VMD_Kneel_Socket_HandsBehindHead_Left");
                string scenePath    = GetArg(args, "-motionScene", "Assets/Scenes/MilltinaMotionTest.unity");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                    throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var srcClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(srcClipPath);
                if (srcClip == null)
                    throw new FileNotFoundException($"Missing source clip: {srcClipPath}");

                EnsureAssetFolder(outputFolder);
                string outPath = $"{outputFolder.TrimEnd('/')}/{clipName}.anim";

                var bindings = AnimationUtility.GetCurveBindings(srcClip);
                var srcCurves = new Dictionary<string, (EditorCurveBinding binding, AnimationCurve curve)>(StringComparer.Ordinal);
                foreach (var b in bindings)
                {
                    if (string.IsNullOrEmpty(b.path) && b.type == typeof(Animator))
                    {
                        var c = AnimationUtility.GetEditorCurve(srcClip, b);
                        if (c != null) srcCurves[b.propertyName] = (b, c);
                    }
                }

                var mirrored = new AnimationClip
                {
                    name = clipName,
                    frameRate = srcClip.frameRate
                };

                static AnimationCurve NegateCurve(AnimationCurve c)
                {
                    var keys = c.keys;
                    for (int i = 0; i < keys.Length; i++)
                    {
                        keys[i].value = -keys[i].value;
                        keys[i].inTangent = -keys[i].inTangent;
                        keys[i].outTangent = -keys[i].outTangent;
                    }
                    return new AnimationCurve(keys);
                }

                static AnimationCurve CloneCurve(AnimationCurve c) => new AnimationCurve(c.keys);

                static string SwapSidePrefix(string prop)
                {
                    if (prop.StartsWith("Left ", StringComparison.Ordinal)) return "Right " + prop.Substring(5);
                    if (prop.StartsWith("Right ", StringComparison.Ordinal)) return "Left " + prop.Substring(6);
                    if (prop.StartsWith("LeftHand.", StringComparison.Ordinal)) return "RightHand." + prop.Substring(9);
                    if (prop.StartsWith("RightHand.", StringComparison.Ordinal)) return "LeftHand." + prop.Substring(10);
                    if (prop.StartsWith("LeftFootT.", StringComparison.Ordinal)) return "RightFootT." + prop.Substring(10);
                    if (prop.StartsWith("RightFootT.", StringComparison.Ordinal)) return "LeftFootT." + prop.Substring(11);
                    if (prop.StartsWith("LeftHandT.", StringComparison.Ordinal)) return "RightHandT." + prop.Substring(10);
                    if (prop.StartsWith("RightHandT.", StringComparison.Ordinal)) return "LeftHandT." + prop.Substring(11);
                    return prop;
                }

                static bool IsCenterLateralMuscle(string prop)
                {
                    if (prop.StartsWith("Left ", StringComparison.Ordinal) || prop.StartsWith("Right ", StringComparison.Ordinal))
                        return false;
                    return prop.IndexOf("Left-Right", StringComparison.Ordinal) >= 0;
                }

                var handled = new HashSet<string>(StringComparer.Ordinal);

                // 1. Reflect quaternion groups:
                //    - RootQ: sagittal X-mirror M*R*M => (x, -y, -z, w)
                //    - LeftFootQ <-> RightFootQ and LeftHandQ <-> RightHandQ:
                //      Unity Humanoid IK goal local Z is lateral, so M_world * R * M_localZ = RotX(180)*q*RotZ(180) => (-z, w, x, y)
                void WriteMirroredQuatGroup(string srcPrefix, string dstPrefix, bool isGoalQuat)
                {
                    string kx = srcPrefix + ".x", ky = srcPrefix + ".y", kz = srcPrefix + ".z", kw = srcPrefix + ".w";
                    if (!srcCurves.TryGetValue(kx, out var cx) || !srcCurves.TryGetValue(ky, out var cy) ||
                        !srcCurves.TryGetValue(kz, out var cz) || !srcCurves.TryGetValue(kw, out var cw))
                        return;
                    handled.Add(kx); handled.Add(ky); handled.Add(kz); handled.Add(kw);

                    var kRef = cx.curve.keys;
                    int n = kRef.Length;
                    var outX = new Keyframe[n]; var outY = new Keyframe[n]; var outZ = new Keyframe[n]; var outW = new Keyframe[n];
                    Quaternion prev = Quaternion.identity;
                    for (int i = 0; i < n; i++)
                    {
                        float t = kRef[i].time;
                        float x = cx.curve.Evaluate(t);
                        float y = cy.curve.Evaluate(t);
                        float z = cz.curve.Evaluate(t);
                        float w = cw.curve.Evaluate(t);
                        Quaternion q = isGoalQuat
                            ? new Quaternion(-z, w, x, y).normalized
                            : new Quaternion(x, -y, -z, w).normalized;
                        if (i > 0 && Quaternion.Dot(prev, q) < 0f)
                            q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                        prev = q;
                        outX[i] = new Keyframe(t, q.x);
                        outY[i] = new Keyframe(t, q.y);
                        outZ[i] = new Keyframe(t, q.z);
                        outW[i] = new Keyframe(t, q.w);
                    }
                    SetSmoothCurve(mirrored, EditorCurveBinding.FloatCurve("", typeof(Animator), dstPrefix + ".x"), outX);
                    SetSmoothCurve(mirrored, EditorCurveBinding.FloatCurve("", typeof(Animator), dstPrefix + ".y"), outY);
                    SetSmoothCurve(mirrored, EditorCurveBinding.FloatCurve("", typeof(Animator), dstPrefix + ".z"), outZ);
                    SetSmoothCurve(mirrored, EditorCurveBinding.FloatCurve("", typeof(Animator), dstPrefix + ".w"), outW);
                }

                WriteMirroredQuatGroup("RootQ", "RootQ", false);
                WriteMirroredQuatGroup("LeftFootQ", "RightFootQ", true);
                WriteMirroredQuatGroup("RightFootQ", "LeftFootQ", true);
                WriteMirroredQuatGroup("LeftHandQ", "RightHandQ", true);
                WriteMirroredQuatGroup("RightHandQ", "LeftHandQ", true);

                // 2. Transform all remaining Animator curves (RootT, FootT/HandT, center & bilateral muscles)
                foreach (var kv in srcCurves)
                {
                    string prop = kv.Key;
                    if (handled.Contains(prop)) continue;
                    string dstProp = SwapSidePrefix(prop);
                    bool negate = prop == "RootT.x"
                        || prop == "LeftFootT.x" || prop == "RightFootT.x"
                        || prop == "LeftHandT.x" || prop == "RightHandT.x"
                        || IsCenterLateralMuscle(prop);
                    var outCurve = negate ? NegateCurve(kv.Value.curve) : CloneCurve(kv.Value.curve);
                    AnimationUtility.SetEditorCurve(mirrored, EditorCurveBinding.FloatCurve("", typeof(Animator), dstProp), outCurve);
                }

                // Preserve non-Animator bindings verbatim if any exist
                foreach (var b in bindings)
                {
                    if (string.IsNullOrEmpty(b.path) && b.type == typeof(Animator)) continue;
                    var c = AnimationUtility.GetEditorCurve(srcClip, b);
                    if (c != null) AnimationUtility.SetEditorCurve(mirrored, b, CloneCurve(c));
                }

                var settings = AnimationUtility.GetAnimationClipSettings(srcClip);
                AnimationUtility.SetAnimationClipSettings(mirrored, settings);

                // 3. Closed-loop sync FootT to mirrored FK (eliminates FootIK offset drift),
                //    save asset, and quantitatively verify world-space bone mirror accuracy (FootIK=OFF & ON).
                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (harness == null) throw new InvalidOperationException("No SoftBodyTestHarness found in motion scene.");
                harness.PrepareDeterministicDemo();
                harness.SelectVariant(0);
                GameObject go = harness.variantInstances[0];
                var anim = go.GetComponentInChildren<Animator>(true);
                anim.enabled = true;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                // Closed-loop synchronize LeftFootT/RightFootT onto mirrored FK foot positions so FootIK=ON matches FootIK=OFF to 0.0mm
                var bLTx = EditorCurveBinding.FloatCurve("", typeof(Animator), "LeftFootT.x");
                var bLTy = EditorCurveBinding.FloatCurve("", typeof(Animator), "LeftFootT.y");
                var bLTz = EditorCurveBinding.FloatCurve("", typeof(Animator), "LeftFootT.z");
                var bRTx = EditorCurveBinding.FloatCurve("", typeof(Animator), "RightFootT.x");
                var bRTy = EditorCurveBinding.FloatCurve("", typeof(Animator), "RightFootT.y");
                var bRTz = EditorCurveBinding.FloatCurve("", typeof(Animator), "RightFootT.z");
                Transform lFootT = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rFootT = anim.GetBoneTransform(HumanBodyBones.RightFoot);
                if (lFootT != null && rFootT != null &&
                    AnimationUtility.GetEditorCurve(mirrored, bLTx) != null &&
                    AnimationUtility.GetEditorCurve(mirrored, bRTx) != null)
                {
                    var refKeys = AnimationUtility.GetEditorCurve(mirrored, bLTx).keys;
                    int sn = refKeys.Length;
                    var sTimes = new float[sn];
                    var fkL = new Vector3[sn];
                    var fkR = new Vector3[sn];
                    var bodyRot = new Quaternion[sn];

                    var cRQxs = AnimationUtility.GetEditorCurve(mirrored, EditorCurveBinding.FloatCurve("", typeof(Animator), "RootQ.x"));
                    var cRQys = AnimationUtility.GetEditorCurve(mirrored, EditorCurveBinding.FloatCurve("", typeof(Animator), "RootQ.y"));
                    var cRQzs = AnimationUtility.GetEditorCurve(mirrored, EditorCurveBinding.FloatCurve("", typeof(Animator), "RootQ.z"));
                    var cRQws = AnimationUtility.GetEditorCurve(mirrored, EditorCurveBinding.FloatCurve("", typeof(Animator), "RootQ.w"));

                    var gFk = PlayableGraph.Create("MirrorSyncFK"); gFk.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var oFk = AnimationPlayableOutput.Create(gFk, "Anim", anim);
                    var pFk = AnimationClipPlayable.Create(gFk, mirrored); pFk.SetApplyFootIK(false); pFk.SetApplyPlayableIK(false);
                    oFk.SetSourcePlayable(pFk); gFk.Play();
                    for (int i = 0; i < sn; i++)
                    {
                        sTimes[i] = refKeys[i].time;
                        pFk.SetTime(sTimes[i]); gFk.Evaluate(0f);
                        fkL[i] = lFootT.position;
                        fkR[i] = rFootT.position;
                        bodyRot[i] = (cRQxs != null && cRQys != null && cRQzs != null && cRQws != null)
                            ? new Quaternion(cRQxs.Evaluate(sTimes[i]), cRQys.Evaluate(sTimes[i]), cRQzs.Evaluate(sTimes[i]), cRQws.Evaluate(sTimes[i])).normalized
                            : Quaternion.identity;
                    }
                    gFk.Destroy();

                    float hScale = Mathf.Max(0.1f, anim.humanScale);
                    for (int iter = 0; iter < 6; iter++)
                    {
                        var cLTx = AnimationUtility.GetEditorCurve(mirrored, bLTx);
                        var cLTy = AnimationUtility.GetEditorCurve(mirrored, bLTy);
                        var cLTz = AnimationUtility.GetEditorCurve(mirrored, bLTz);
                        var cRTx = AnimationUtility.GetEditorCurve(mirrored, bRTx);
                        var cRTy = AnimationUtility.GetEditorCurve(mirrored, bRTy);
                        var cRTz = AnimationUtility.GetEditorCurve(mirrored, bRTz);
                        var kLTx = new Keyframe[sn]; var kLTy = new Keyframe[sn]; var kLTz = new Keyframe[sn];
                        var kRTx = new Keyframe[sn]; var kRTy = new Keyframe[sn]; var kRTz = new Keyframe[sn];

                        var gIk = PlayableGraph.Create("MirrorSyncFootT"); gIk.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var oIk = AnimationPlayableOutput.Create(gIk, "Anim", anim);
                        var pIk = AnimationClipPlayable.Create(gIk, mirrored); pIk.SetApplyFootIK(true); pIk.SetApplyPlayableIK(false);
                        oIk.SetSourcePlayable(pIk); gIk.Play();
                        for (int i = 0; i < sn; i++)
                        {
                            float t = sTimes[i]; pIk.SetTime(t); gIk.Evaluate(0f);
                            Quaternion invB = Quaternion.Inverse(bodyRot[i]);
                            Vector3 errL = invB * (fkL[i] - lFootT.position) / hScale;
                            Vector3 errR = invB * (fkR[i] - rFootT.position) / hScale;
                            kLTx[i] = new Keyframe(t, cLTx.Evaluate(t) + errL.x);
                            kLTy[i] = new Keyframe(t, cLTy.Evaluate(t) + errL.y);
                            kLTz[i] = new Keyframe(t, cLTz.Evaluate(t) + errL.z);
                            kRTx[i] = new Keyframe(t, cRTx.Evaluate(t) + errR.x);
                            kRTy[i] = new Keyframe(t, cRTy.Evaluate(t) + errR.y);
                            kRTz[i] = new Keyframe(t, cRTz.Evaluate(t) + errR.z);
                        }
                        gIk.Destroy();

                        SetSmoothCurve(mirrored, bLTx, kLTx); SetSmoothCurve(mirrored, bLTy, kLTy); SetSmoothCurve(mirrored, bLTz, kLTz);
                        SetSmoothCurve(mirrored, bRTx, kRTx); SetSmoothCurve(mirrored, bRTy, kRTy); SetSmoothCurve(mirrored, bRTz, kRTz);
                    }
                }

                if (AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath) != null)
                    AssetDatabase.DeleteAsset(outPath);
                AssetDatabase.CreateAsset(mirrored, outPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                var savedMir = AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);
                HumanBodyBones[] centerBones = { HumanBodyBones.Hips, HumanBodyBones.Chest, HumanBodyBones.Head };
                (HumanBodyBones l, HumanBodyBones r, string tag)[] pairBones =
                {
                    (HumanBodyBones.LeftUpperArm,  HumanBodyBones.RightUpperArm,  "UpperArm"),
                    (HumanBodyBones.LeftLowerArm,  HumanBodyBones.RightLowerArm,  "LowerArm"),
                    (HumanBodyBones.LeftHand,      HumanBodyBones.RightHand,      "Hand"),
                    (HumanBodyBones.LeftUpperLeg,  HumanBodyBones.RightUpperLeg,  "UpperLeg"),
                    (HumanBodyBones.LeftLowerLeg,  HumanBodyBones.RightLowerLeg,  "LowerLeg"),
                    (HumanBodyBones.LeftFoot,      HumanBodyBones.RightFoot,      "Foot")
                };

                float maxErrFkMm = 0f, maxErrIkMm = 0f;
                int evalN = 12;
                foreach (bool footIK in new[] { false, true })
                {
                    var origCenter = new Vector3[evalN, centerBones.Length];
                    var origL = new Vector3[evalN, pairBones.Length];
                    var origR = new Vector3[evalN, pairBones.Length];

                    var gSrc = PlayableGraph.Create("MirrorVerifySrc");
                    gSrc.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var oSrc = AnimationPlayableOutput.Create(gSrc, "Anim", anim);
                    var pSrc = AnimationClipPlayable.Create(gSrc, srcClip);
                    pSrc.SetApplyFootIK(footIK); pSrc.SetApplyPlayableIK(false);
                    oSrc.SetSourcePlayable(pSrc); gSrc.Play();
                    for (int k = 0; k < evalN; k++)
                    {
                        pSrc.SetTime((double)k / evalN * Mathf.Max(0.05f, srcClip.length));
                        gSrc.Evaluate(0f);
                        for (int ci = 0; ci < centerBones.Length; ci++)
                            origCenter[k, ci] = anim.GetBoneTransform(centerBones[ci]).position;
                        for (int pi = 0; pi < pairBones.Length; pi++)
                        {
                            origL[k, pi] = anim.GetBoneTransform(pairBones[pi].l).position;
                            origR[k, pi] = anim.GetBoneTransform(pairBones[pi].r).position;
                        }
                    }
                    gSrc.Destroy();

                    float maxCenterMm = 0f, maxArmMm = 0f, maxHandMm = 0f, maxLegMm = 0f, maxFootMm = 0f;
                    var gMir = PlayableGraph.Create("MirrorVerifyMir");
                    gMir.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var oMir = AnimationPlayableOutput.Create(gMir, "Anim", anim);
                    var pMir = AnimationClipPlayable.Create(gMir, savedMir);
                    pMir.SetApplyFootIK(footIK); pMir.SetApplyPlayableIK(false);
                    oMir.SetSourcePlayable(pMir); gMir.Play();
                    for (int k = 0; k < evalN; k++)
                    {
                        pMir.SetTime((double)k / evalN * Mathf.Max(0.05f, savedMir.length));
                        gMir.Evaluate(0f);
                        for (int ci = 0; ci < centerBones.Length; ci++)
                        {
                            Vector3 o = origCenter[k, ci];
                            Vector3 expected = new Vector3(-o.x, o.y, o.z);
                            float errMm = Vector3.Distance(anim.GetBoneTransform(centerBones[ci]).position, expected) * 1000f;
                            if (errMm > maxCenterMm) maxCenterMm = errMm;
                        }
                        for (int pi = 0; pi < pairBones.Length; pi++)
                        {
                            Vector3 oL = origL[k, pi];
                            Vector3 oR = origR[k, pi];
                            Vector3 expR = new Vector3(-oL.x, oL.y, oL.z);
                            Vector3 expL = new Vector3(-oR.x, oR.y, oR.z);
                            float errL = Vector3.Distance(anim.GetBoneTransform(pairBones[pi].l).position, expL) * 1000f;
                            float errR = Vector3.Distance(anim.GetBoneTransform(pairBones[pi].r).position, expR) * 1000f;
                            float e = Mathf.Max(errL, errR);
                            if (pi <= 1 && e > maxArmMm) maxArmMm = e;
                            else if (pi == 2 && e > maxHandMm) maxHandMm = e;
                            else if (pi <= 4 && e > maxLegMm) maxLegMm = e;
                            else if (pi == 5 && e > maxFootMm) maxFootMm = e;
                        }
                    }
                    gMir.Destroy();

                    float overall = Mathf.Max(maxCenterMm, Mathf.Max(Mathf.Max(maxArmMm, maxHandMm), Mathf.Max(maxLegMm, maxFootMm)));
                    if (footIK) maxErrIkMm = overall;
                    else maxErrFkMm = overall;

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "MIRROR_VERIFY_DIAG[FootIK={0}]: MaxAll={1:F2}mm | Center={2:F2}mm Arm={3:F2}mm Hand={4:F2}mm Leg={5:F2}mm Foot={6:F2}mm",
                        footIK ? "ON" : "OFF", overall, maxCenterMm, maxArmMm, maxHandMm, maxLegMm, maxFootMm));
                }

                Debug.Log("RESULT_JSON:" + string.Format(CultureInfo.InvariantCulture,
                    "{{\"source_clip\":\"{0}\",\"mirrored_clip\":\"{1}\",\"duration_sec\":{2:F3},\"fps\":{3:F1},\"curves\":{4},\"max_err_fk_mm\":{5:F2},\"max_err_ik_mm\":{6:F2}",
                    srcClipPath, outPath, savedMir.length, savedMir.frameRate, AnimationUtility.GetCurveBindings(savedMir).Length, maxErrFkMm, maxErrIkMm) + "}");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("MIRROR_CLIP_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Derives fixed-ground supine (hook-lying: lightly bent knees, flat soles on floor, zero body drift)
        /// Humanoid AnimationClips by combining a grounded analytical supine lower-body/torso pose with the
        /// upper-body (shoulders/arms/hands/fingers) pumping curves from one or more approved source clips.
        /// Supports -diagnoseOnly true for fast non-destructive verification.
        /// </summary>
        public static void DeriveSupineUpperOnFixedLowerBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string sourcePairsArg = GetArg(args, "-sourcePairs",
                    "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_005_Alt01.anim=Supine_Alt01;" +
                    "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_003.anim=Supine_Motion03");
                string outputFolder = GetArg(args, "-outputFolder", "Assets/GameCharacters/Common/Motions/Supine_Derived");
                string scenePath = GetArg(args, "-motionScene", "Assets/Scenes/MilltinaMotionTest.unity");
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                float kneeFlexDeg = float.Parse(GetArg(args, "-kneeFlexDeg", "1.0"), CultureInfo.InvariantCulture);
                bool extendedLegs = !string.Equals(GetArg(args, "-extendedLegs", "true"), "false", StringComparison.OrdinalIgnoreCase);
                float legSpreadX = float.Parse(GetArg(args, "-legSpreadX", "0.125"), CultureInfo.InvariantCulture);
                float kneeOutwardX = float.Parse(GetArg(args, "-kneeOutwardX", "0.115"), CultureInfo.InvariantCulture);
                float toeOutDeg = float.Parse(GetArg(args, "-toeOutDeg", "10.0"), CultureInfo.InvariantCulture);
                float spineFB = float.Parse(GetArg(args, "-spineFB", "0.0"), CultureInfo.InvariantCulture);
                float chestFB = float.Parse(GetArg(args, "-chestFB", "0.0"), CultureInfo.InvariantCulture);
                float neckNod = float.Parse(GetArg(args, "-neckNod", "-0.20"), CultureInfo.InvariantCulture);
                float headNod = float.Parse(GetArg(args, "-headNod", "-0.15"), CultureInfo.InvariantCulture);
                float armFloorClearM = float.Parse(GetArg(args, "-armFloorClearanceMeters", "0.006"), CultureInfo.InvariantCulture);
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                EnsureAssetFolder(outputFolder);

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid())
                    throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (harness == null)
                    throw new InvalidOperationException("No SoftBodyTestHarness found in motion scene.");
                harness.PrepareDeterministicDemo();
                int safeVarIdx = Mathf.Clamp(variantIndex, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
                harness.SelectVariant(safeVarIdx);
                GameObject charGo = harness.variantInstances[safeVarIdx];
                if (charGo == null)
                    throw new InvalidOperationException($"Variant {safeVarIdx} is null.");

                var animator = charGo.GetComponentInChildren<Animator>(true);
                var bodySmr = FindBodySkinnedMesh(charGo);
                if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
                    throw new InvalidOperationException("Valid Humanoid Animator required.");
                if (bodySmr == null || bodySmr.sharedMesh == null)
                    throw new InvalidOperationException("Body SkinnedMeshRenderer required.");

                bool prevAnimEnabled = animator.enabled;
                bool prevAnimRootMotion = animator.applyRootMotion;
                AnimatorCullingMode prevAnimCulling = animator.cullingMode;

                var allSmrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                var savedSmrForce = new bool[allSmrs.Length];
                var savedSmrOff = new bool[allSmrs.Length];
                var savedSmrQuality = new SkinQuality[allSmrs.Length];
                for (int si = 0; si < allSmrs.Length; si++)
                {
                    savedSmrForce[si] = allSmrs[si].forceMatrixRecalculationPerRender;
                    savedSmrOff[si] = allSmrs[si].updateWhenOffscreen;
                    savedSmrQuality[si] = allSmrs[si].quality;
                }
                bool savedForce = bodySmr.forceMatrixRecalculationPerRender;
                bool savedOff = bodySmr.updateWhenOffscreen;
                SkinQuality savedBodyQuality = bodySmr.quality;

                var springs = charGo.GetComponentsInChildren<VRM.VRMSpringBone>(true);
                var savedSpringTypes = new VRM.VRMSpringBone.SpringBoneUpdateType[springs.Length];
                for (int si = 0; si < springs.Length; si++)
                    savedSpringTypes[si] = springs[si].m_updateType;

                HumanPoseHandler handler = null;
                Mesh bakeMesh = null;

                try
                {
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                // Material/texture gate
                int matsTotal = 0, matsWithTex = 0, errShaders = 0;
                var seenMats = new HashSet<Material>();
                foreach (var smr in allSmrs)
                {
                    foreach (var m in smr.sharedMaterials)
                    {
                        if (m == null || !seenMats.Add(m)) continue;
                        matsTotal++;
                        if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errShaders++;
                        if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                            (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                            matsWithTex++;
                    }
                }
                Debug.Log($"SUPINE_DERIVE_MATS: Char={charGo.name} MatsWithTex={matsWithTex}/{matsTotal} ErrShaders={errShaders}");
                if (errShaders > 0 || matsWithTex < matsTotal)
                    throw new InvalidOperationException($"Material/Texture gate failed: MatsWithTex={matsWithTex}/{matsTotal}, ErrShaders={errShaders}");

                var pairEntries = new List<(string srcPath, string outName)>();
                foreach (string rawTok in sourcePairsArg.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string tok = rawTok.Trim();
                    int eq = tok.IndexOf('=');
                    if (eq <= 0 || eq >= tok.Length - 1) continue;
                    pairEntries.Add((tok.Substring(0, eq).Trim(), tok.Substring(eq + 1).Trim()));
                }
                if (pairEntries.Count == 0)
                    throw new InvalidOperationException("No valid -sourcePairs entries parsed.");

                handler = new HumanPoseHandler(animator.avatar, animator.transform);
                int muscleCount = HumanTrait.MuscleCount;
                string[] muscleNames = HumanTrait.MuscleName;
                float hScale = Mathf.Max(0.1f, animator.humanScale);

                int FindMuscle(string exactName)
                {
                    for (int i = 0; i < muscleCount; i++)
                        if (string.Equals(muscleNames[i], exactName, StringComparison.Ordinal)) return i;
                    return -1;
                }

                bool IsUpperArmOrHandMuscle(string name)
                {
                    return name.StartsWith("Left Shoulder", StringComparison.Ordinal) ||
                           name.StartsWith("Right Shoulder", StringComparison.Ordinal) ||
                           name.StartsWith("Left Arm", StringComparison.Ordinal) ||
                           name.StartsWith("Right Arm", StringComparison.Ordinal) ||
                           name.StartsWith("Left Forearm", StringComparison.Ordinal) ||
                           name.StartsWith("Right Forearm", StringComparison.Ordinal) ||
                           name.StartsWith("Left Hand", StringComparison.Ordinal) ||
                           name.StartsWith("Right Hand", StringComparison.Ordinal) ||
                           name.StartsWith("LeftHand.", StringComparison.Ordinal) ||
                           name.StartsWith("RightHand.", StringComparison.Ordinal);
                }

                // Collect bone transforms
                Transform hipsT = animator.GetBoneTransform(HumanBodyBones.Hips);
                Transform spineT = animator.GetBoneTransform(HumanBodyBones.Spine);
                Transform chestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                Transform upperChestT = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                Transform neckT = animator.GetBoneTransform(HumanBodyBones.Neck);
                Transform headT = animator.GetBoneTransform(HumanBodyBones.Head);
                Transform lUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                Transform lLowerLeg = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform lFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform lToes = animator.GetBoneTransform(HumanBodyBones.LeftToes);
                Transform rUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                Transform rLowerLeg = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                Transform rFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                Transform rToes = animator.GetBoneTransform(HumanBodyBones.RightToes);
                Transform lUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                Transform lLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform rUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                Transform rLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);

                // Collect vertex sets weighted to torso/back, head, left foot, right foot on bodySmr
                var torsoVerts = new List<int>();
                var headVerts = new List<int>();
                var lFootVerts = new List<int>();
                var rFootVerts = new List<int>();
                var armVerts = new List<int>();
                var thighVerts = new List<int>();
                var calfVerts = new List<int>();
                {
                    var bones = bodySmr.bones;
                    var torsoSet = new HashSet<int>();
                    var headSet = new HashSet<int>();
                    var lfSet = new HashSet<int>();
                    var rfSet = new HashSet<int>();
                    var armSet = new HashSet<int>();
                    var thighSet = new HashSet<int>();
                    var calfSet = new HashSet<int>();

                    void AddTree(Transform root, HashSet<int> set, bool includeChildren)
                    {
                        if (root == null) return;
                        var ts = includeChildren ? new HashSet<Transform>(root.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform> { root };
                        for (int bi = 0; bi < bones.Length; bi++)
                            if (bones[bi] != null && ts.Contains(bones[bi])) set.Add(bi);
                    }
                    AddTree(hipsT, torsoSet, false);
                    AddTree(spineT, torsoSet, false);
                    AddTree(chestT, torsoSet, false);
                    AddTree(upperChestT, torsoSet, false);
                    AddTree(neckT, torsoSet, false);
                    AddTree(headT, headSet, true);
                    AddTree(lFoot, lfSet, true);
                    AddTree(rFoot, rfSet, true);
                    AddTree(lUpperArm, armSet, true);
                    AddTree(rUpperArm, armSet, true);
                    AddTree(lUpperLeg, thighSet, false);
                    AddTree(rUpperLeg, thighSet, false);
                    AddTree(lLowerLeg, calfSet, false);
                    AddTree(rLowerLeg, calfSet, false);

                    var bws = bodySmr.sharedMesh.boneWeights;
                    for (int vi = 0; vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        float wT = (torsoSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (torsoSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                   (torsoSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (torsoSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wH = (headSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (headSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                   (headSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (headSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wLF = (lfSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (lfSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                    (lfSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (lfSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wRF = (rfSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (rfSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                    (rfSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (rfSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wA = (armSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (armSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                   (armSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (armSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wTh = (thighSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (thighSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                    (thighSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (thighSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wCa = (calfSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (calfSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                    (calfSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (calfSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wT >= 0.50f) torsoVerts.Add(vi);
                        if (wH >= 0.50f) headVerts.Add(vi);
                        if (wLF >= 0.50f) lFootVerts.Add(vi);
                        if (wRF >= 0.50f) rFootVerts.Add(vi);
                        if (wA >= 0.50f) armVerts.Add(vi);
                        if (wTh >= 0.50f) thighVerts.Add(vi);
                        if (wCa >= 0.50f) calfVerts.Add(vi);
                    }
                }

                bakeMesh = new Mesh();
                var faceHeadSmrs = new List<SkinnedMeshRenderer>();
                var hairSmrs = new List<SkinnedMeshRenderer>();
                var allHairSmrs = new List<SkinnedMeshRenderer>();
                var smrNamesLog = new List<string>();
                for (int si = 0; si < allSmrs.Length; si++)
                {
                    allSmrs[si].forceMatrixRecalculationPerRender = true;
                    allSmrs[si].updateWhenOffscreen = true;
                    allSmrs[si].quality = SkinQuality.Bone4;
                    smrNamesLog.Add(allSmrs[si].name);
                    if (allSmrs[si] == bodySmr) continue;
                    string sn = allSmrs[si].name;
                    if (sn.IndexOf("hair", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        allHairSmrs.Add(allSmrs[si]);
                        if (sn.IndexOf("hair_base", StringComparison.OrdinalIgnoreCase) >= 0)
                            hairSmrs.Add(allSmrs[si]);
                    }
                    else if (string.Equals(sn, "Body", StringComparison.OrdinalIgnoreCase) ||
                             sn.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             sn.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             sn.IndexOf("eye", StringComparison.OrdinalIgnoreCase) >= 0)
                        faceHeadSmrs.Add(allSmrs[si]);
                }
                Debug.Log($"SUPINE_DERIVE_SMRS: All=[{string.Join(",", smrNamesLog)}] Face=[{string.Join(",", faceHeadSmrs.Select(s => s.name))}] HairBase=[{string.Join(",", hairSmrs.Select(s => s.name))}] AllHair=[{string.Join(",", allHairSmrs.Select(s => s.name))}]");
                bodySmr.forceMatrixRecalculationPerRender = true;
                bodySmr.updateWhenOffscreen = true;
                bodySmr.quality = SkinQuality.Bone4;

                // 1. Calibrate upright T-pose limb lengths, zero-twist rest frames, and exact ankle-to-sole thickness
                HumanPose tpose = new HumanPose
                {
                    bodyPosition = new Vector3(0f, 1.0f, 0f),
                    bodyRotation = Quaternion.identity,
                    muscles = new float[muscleCount]
                };
                handler.SetHumanPose(ref tpose);

                float thighLenL = Vector3.Distance(lUpperLeg.position, lLowerLeg.position);
                float shinLenL = Vector3.Distance(lLowerLeg.position, lFoot.position);
                float thighLenR = Vector3.Distance(rUpperLeg.position, rLowerLeg.position);
                float shinLenR = Vector3.Distance(rLowerLeg.position, rFoot.position);

                Quaternion ComputeInvRestLimb(Transform a, Transform b)
                {
                    Vector3 d = (b.position - a.position).normalized;
                    Vector3 f = Vector3.Cross(d, Vector3.right).normalized;
                    if (f.sqrMagnitude < 1e-5f) f = Vector3.forward;
                    Quaternion frame = Quaternion.LookRotation(f, -d);
                    return Quaternion.Inverse(frame) * a.rotation;
                }
                Quaternion invRestUL_L = ComputeInvRestLimb(lUpperLeg, lLowerLeg);
                Quaternion invRestLL_L = ComputeInvRestLimb(lLowerLeg, lFoot);
                Quaternion invRestUL_R = ComputeInvRestLimb(rUpperLeg, rLowerLeg);
                Quaternion invRestLL_R = ComputeInvRestLimb(rLowerLeg, rFoot);
                Quaternion restStandFootL = lFoot.rotation;
                Quaternion restStandFootR = rFoot.rotation;
                Quaternion restLocalToesL = lToes != null ? Quaternion.Inverse(lFoot.rotation) * lToes.rotation : Quaternion.identity;
                Quaternion restLocalToesR = rToes != null ? Quaternion.Inverse(rFoot.rotation) * rToes.rotation : Quaternion.identity;

                float MeasureMinY(List<int> vList)
                {
                    bodySmr.BakeMesh(bakeMesh);
                    var vv = bakeMesh.vertices;
                    var l2w = bodySmr.transform.localToWorldMatrix;
                    float minY = float.MaxValue;
                    for (int i = 0; i < vList.Count; i++)
                    {
                        float y = l2w.MultiplyPoint3x4(vv[vList[i]]).y;
                        if (y < minY) minY = y;
                    }
                    return minY < 1e5f ? minY : 0f;
                }

                void MeasureFootHeelToeMinY(List<int> vList, Transform footBone, out float heelMinY, out float toeMinY, out float overallMinY)
                {
                    bodySmr.BakeMesh(bakeMesh);
                    var vv = bakeMesh.vertices;
                    var l2w = bodySmr.transform.localToWorldMatrix;
                    float fz = footBone.position.z;
                    heelMinY = float.MaxValue;
                    toeMinY = float.MaxValue;
                    overallMinY = float.MaxValue;
                    for (int i = 0; i < vList.Count; i++)
                    {
                        Vector3 wp = l2w.MultiplyPoint3x4(vv[vList[i]]);
                        if (wp.y < overallMinY) overallMinY = wp.y;
                        if (wp.z <= fz + 0.025f) { if (wp.y < heelMinY) heelMinY = wp.y; }
                        if (wp.z >= fz + 0.055f) { if (wp.y < toeMinY) toeMinY = wp.y; }
                    }
                    if (overallMinY > 1e5f) overallMinY = 0f;
                    if (heelMinY > 1e5f) heelMinY = overallMinY;
                    if (toeMinY > 1e5f) toeMinY = overallMinY;
                }

                void MeasureHeadAndHairMinY(out float faceMinY, out float hairSkullMinY, out float hairAllMinY)
                {
                    faceMinY = MeasureMinY(headVerts);
                    Vector3 headRef = headT != null ? headT.position : Vector3.zero;
                    foreach (var s in faceHeadSmrs)
                    {
                        if (s == null || s.sharedMesh == null) continue;
                        s.BakeMesh(bakeMesh);
                        var vv = bakeMesh.vertices;
                        var l2w = s.transform.localToWorldMatrix;
                        for (int i = 0; i < vv.Length; i++)
                        {
                            float y = l2w.MultiplyPoint3x4(vv[i]).y;
                            if (y < faceMinY) faceMinY = y;
                        }
                    }
                    hairSkullMinY = float.MaxValue;
                    hairAllMinY = float.MaxValue;
                    foreach (var s in hairSmrs)
                    {
                        if (s == null || s.sharedMesh == null) continue;
                        s.BakeMesh(bakeMesh);
                        var vv = bakeMesh.vertices;
                        var l2w = s.transform.localToWorldMatrix;
                        for (int i = 0; i < vv.Length; i++)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(vv[i]);
                            if (wp.y < hairSkullMinY) hairSkullMinY = wp.y;
                        }
                    }
                    foreach (var s in allHairSmrs)
                    {
                        if (s == null || s.sharedMesh == null) continue;
                        s.BakeMesh(bakeMesh);
                        var vv = bakeMesh.vertices;
                        var l2w = s.transform.localToWorldMatrix;
                        for (int i = 0; i < vv.Length; i++)
                        {
                            float y = l2w.MultiplyPoint3x4(vv[i]).y;
                            if (y < hairAllMinY) hairAllMinY = y;
                        }
                    }
                    if (hairSkullMinY > 1e5f) hairSkullMinY = faceMinY;
                    if (hairAllMinY > 1e5f) hairAllMinY = faceMinY;
                }

                void MeasureWorstHairSmr(out string worstName, out float worstMinY)
                {
                    worstName = "none";
                    worstMinY = float.MaxValue;
                    foreach (var s in allHairSmrs)
                    {
                        if (s == null || s.sharedMesh == null) continue;
                        s.BakeMesh(bakeMesh);
                        var vv = bakeMesh.vertices;
                        var l2w = s.transform.localToWorldMatrix;
                        float sMin = float.MaxValue;
                        for (int i = 0; i < vv.Length; i++)
                        {
                            float y = l2w.MultiplyPoint3x4(vv[i]).y;
                            if (y < sMin) sMin = y;
                        }
                        if (sMin < worstMinY) { worstMinY = sMin; worstName = s.name; }
                    }
                    if (worstMinY > 1e5f) worstMinY = 0f;
                }

                void MeasureThighProxDistMinY(out float proxMinY, out float distMinY, out float overallMinY)
                {
                    bodySmr.BakeMesh(bakeMesh);
                    var vv = bakeMesh.vertices;
                    var l2w = bodySmr.transform.localToWorldMatrix;
                    float zHip = 0.5f * (lUpperLeg.position.z + rUpperLeg.position.z);
                    float zKnee = 0.5f * (lLowerLeg.position.z + rLowerLeg.position.z);
                    float zSplit = 0.5f * (zHip + zKnee);
                    proxMinY = float.MaxValue;
                    distMinY = float.MaxValue;
                    overallMinY = float.MaxValue;
                    for (int i = 0; i < thighVerts.Count; i++)
                    {
                        Vector3 wp = l2w.MultiplyPoint3x4(vv[thighVerts[i]]);
                        if (wp.y < overallMinY) overallMinY = wp.y;
                        if (wp.z <= zSplit) { if (wp.y < proxMinY) proxMinY = wp.y; }
                        else { if (wp.y < distMinY) distMinY = wp.y; }
                    }
                    if (overallMinY > 1e5f) overallMinY = 0f;
                    if (proxMinY > 1e5f) proxMinY = overallMinY;
                    if (distMinY > 1e5f) distMinY = overallMinY;
                }

                float soleThickL = lFoot.position.y - MeasureMinY(lFootVerts);
                float soleThickR = rFoot.position.y - MeasureMinY(rFootVerts);
                float soleThick = 0.5f * (soleThickL + soleThickR);

                // Also calibrate SoftBody & HandRig in upright rest pose BEFORE testing supine
                var sb = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                var gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                foreach (var sp in springs) { sp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                if (sb != null) { sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset(); sb.StepSoftBody(1f / 30f); }
                if (rig != null) { rig.CacheReferences(); rig.CalibrateSurfaceSockets(true); }
                if (gpz != null) { gpz.CacheReferences(); gpz.CalibrateCleavageSockets(true); }

                // 2. Construct exact grounded supine torso (straight flat back + non-clipping head) + flat-sole hook-lying legs
                int mSpineFB = FindMuscle("Spine Front-Back");
                int mChestFB = FindMuscle("Chest Front-Back");
                int mUpperChestFB = FindMuscle("UpperChest Front-Back");
                int mNeckNod = FindMuscle("Neck Nod Down-Up");
                int mHeadNod = FindMuscle("Head Nod Down-Up");
                int mLArmFB = FindMuscle("Left Arm Front-Back");
                int mRArmFB = FindMuscle("Right Arm Front-Back");
                int mLShFB = FindMuscle("Left Shoulder Front-Back");
                int mRShFB = FindMuscle("Right Shoulder Front-Back");
                int mLFootUD = FindMuscle("Left Foot Up-Down");
                int mRFootUD = FindMuscle("Right Foot Up-Down");
                int mLToesUD = FindMuscle("Left Toes Up-Down");
                int mRToesUD = FindMuscle("Right Toes Up-Down");

                float supinePitchDeg = -90.0f;
                float curSpineFB = spineFB;
                float curChestFB = chestFB;
                float curUpperChestFB = 0f;
                float curHeadNod = headNod;
                float curNeckNod = neckNod;
                HumanPose baseHp = new HumanPose
                {
                    bodyPosition = new Vector3(0f, 0.14f / hScale, 0f),
                    bodyRotation = Quaternion.Euler(supinePitchDeg, 0f, 0f),
                    muscles = new float[muscleCount]
                };

                void ApplyTorsoBase(ref HumanPose hp)
                {
                    hp.bodyRotation = Quaternion.Euler(supinePitchDeg, 0f, 0f);
                    if (mSpineFB >= 0) hp.muscles[mSpineFB] = curSpineFB;
                    if (mChestFB >= 0) hp.muscles[mChestFB] = curChestFB;
                    if (mUpperChestFB >= 0) hp.muscles[mUpperChestFB] = curUpperChestFB;
                    if (mNeckNod >= 0) hp.muscles[mNeckNod] = curNeckNod;
                    if (mHeadNod >= 0) hp.muscles[mHeadNod] = curHeadNod;
                }

                void MeasureBackProfile(out float outButtMinY, out float outMidBackMinY, out float outUpperBackMinY)
                {
                    bodySmr.BakeMesh(bakeMesh);
                    var vv = bakeMesh.vertices;
                    var l2w = bodySmr.transform.localToWorldMatrix;
                    float zHips = hipsT.position.z;
                    float zChest = chestT.position.z;
                    float zButtCut = Mathf.Lerp(zChest, zHips, 0.72f);
                    float zUpperCut = Mathf.Lerp(zChest, zHips, 0.28f);
                    outButtMinY = float.MaxValue;
                    outMidBackMinY = float.MaxValue;
                    outUpperBackMinY = float.MaxValue;
                    for (int i = 0; i < torsoVerts.Count; i++)
                    {
                        Vector3 wp = l2w.MultiplyPoint3x4(vv[torsoVerts[i]]);
                        if (wp.z >= zButtCut) { if (wp.y < outButtMinY) outButtMinY = wp.y; }
                        else if (wp.z <= zUpperCut) { if (wp.y < outUpperBackMinY) outUpperBackMinY = wp.y; }
                        else { if (wp.y < outMidBackMinY) outMidBackMinY = wp.y; }
                    }
                    if (outButtMinY > 1e5f) outButtMinY = 0f;
                    if (outUpperBackMinY > 1e5f) outUpperBackMinY = 0f;
                    if (outMidBackMinY > 1e5f) outMidBackMinY = 0.5f * (outButtMinY + outUpperBackMinY);
                }

                // Empirically probe head lift sign (strictly UPWARD +Y on Face + HairBase)
                float headLiftSign = -1f;
                if (mNeckNod >= 0 && mHeadNod >= 0)
                {
                    curNeckNod = 0f; curHeadNod = 0f;
                    ApplyTorsoBase(ref baseHp);
                    handler.SetHumanPose(ref baseHp);
                    MeasureHeadAndHairMinY(out float f0, out float hs0, out _);
                    float h0 = Mathf.Min(f0, hs0);
                    curNeckNod = 0.20f; curHeadNod = 0.20f;
                    ApplyTorsoBase(ref baseHp);
                    handler.SetHumanPose(ref baseHp);
                    MeasureHeadAndHairMinY(out float f1, out float hs1, out _);
                    float h1 = Mathf.Min(f1, hs1);
                    headLiftSign = (h1 > h0) ? 1f : -1f;
                    curNeckNod = headLiftSign * Mathf.Abs(neckNod);
                    curHeadNod = headLiftSign * Mathf.Abs(headNod);
                }

                // 1) Joint pelvic/spine/leg optimization over (SpineFB, ChestFB, UpperChestFB, UlFb, LLSt):
                //    When extendedLegs=true, adjusts pelvis angle + lumbar/chest + hip flexion/extension + knee straightness
                //    so the ENTIRE thigh (proximal + distal), calf, AND heel rest flush on y = 0.0mm while keeping back/waist low!
                int mLUL_FB_Opt = FindMuscle("Left Upper Leg Front-Back");
                int mRUL_FB_Opt = FindMuscle("Right Upper Leg Front-Back");
                int mLLL_St_Opt = FindMuscle("Left Lower Leg Stretch");
                int mRLL_St_Opt = FindMuscle("Right Lower Leg Stretch");
                float buttMinY = 0f, midBackMinY = 0f, backMinY = 0f, faceMinY = 0f, hairSkullMinY = 0f, hairAllMinY = 0f;
                float bestExtendedLlSt = 1.045f;
                float bestExtendedUlFb = 1.0f;

                float MeasureSignedKneeDeg(Transform uLeg, Transform lLeg, Transform ft)
                {
                    Vector3 vTh = lLeg.position - uLeg.position;
                    Vector3 vSh = ft.position - lLeg.position;
                    float thAng = Mathf.Atan2(vTh.y, Mathf.Max(1e-4f, vTh.z)) * Mathf.Rad2Deg;
                    float shAng = Mathf.Atan2(vSh.y, Mathf.Max(1e-4f, vSh.z)) * Mathf.Rad2Deg;
                    return 180f + (shAng - thAng);
                }

                // Empirically probe d(Foot.y)/d(LLSt) sign so knee leveling ALWAYS moves shin in the right direction!
                float llStLiftSign = 1f;
                if (extendedLegs && mLLL_St_Opt >= 0)
                {
                    ApplyTorsoBase(ref baseHp);
                    baseHp.muscles[mLLL_St_Opt] = 0.90f;
                    handler.SetHumanPose(ref baseHp);
                    float fy0 = lFoot.position.y;
                    baseHp.muscles[mLLL_St_Opt] = 1.05f;
                    handler.SetHumanPose(ref baseHp);
                    float fy1 = lFoot.position.y;
                    llStLiftSign = (fy1 >= fy0) ? 1f : -1f;
                    baseHp.muscles[mLLL_St_Opt] = 0f;
                }

                {
                    float bestScore = float.MaxValue;
                    float bestSpine = spineFB, bestChest = chestFB, bestUpperChest = 0f, bestPitch = -92.0f;
                    float[] spineCands = extendedLegs
                        ? new[] { 0.05f, 0.20f, 0.35f, 0.50f, 0.65f, 0.75f }
                        : new[] { -0.75f, -0.60f, -0.45f, -0.30f, -0.15f, 0.0f, 0.15f, 0.30f };
                    float[] chestCands = extendedLegs
                        ? new[] { -0.45f, -0.30f, -0.15f }
                        : new[] { -0.50f, -0.35f, -0.20f, -0.05f, 0.10f, 0.25f };
                    float[] upperChestCands = (extendedLegs && mUpperChestFB >= 0)
                        ? new[] { -0.45f, -0.30f, -0.15f, 0.0f }
                        : new[] { 0.0f };
                    // Realistic soft-tissue contact compression on rigid anime mesh underside (buttock & calf belly)
                    // prevents plump rigid spheres from propping the entire thigh 2+ cm off the floor while remaining natural from side/3/4 views.
                    const float ButtSoftSinkM = 0.009f;
                    const float CalfSoftSinkM = 0.010f;

                    for (int si = 0; si < spineCands.Length; si++)
                    {
                        for (int ci = 0; ci < chestCands.Length; ci++)
                        {
                            for (int ui = 0; ui < upperChestCands.Length; ui++)
                            {
                                curSpineFB = spineCands[si];
                                curChestFB = chestCands[ci];
                                curUpperChestFB = upperChestCands[ui];
                                supinePitchDeg = -92.0f;
                                for (int pi2 = 0; pi2 < 5; pi2++)
                                {
                                    ApplyTorsoBase(ref baseHp);
                                    handler.SetHumanPose(ref baseHp);
                                    MeasureBackProfile(out float bY, out float mY, out float uY);
                                    float spanZ = Mathf.Max(0.15f, hipsT.position.z - chestT.position.z);
                                    // Level upper back at y = 0 while allowing buttock up to ButtSoftSinkM natural contact compression
                                    float targetButtY = extendedLegs ? -ButtSoftSinkM : 0f;
                                    float diffY = uY - (bY - targetButtY);
                                    float dPitch = Mathf.Clamp(Mathf.Atan2(diffY, spanZ) * Mathf.Rad2Deg, -14.0f, 14.0f);
                                    supinePitchDeg = Mathf.Clamp(supinePitchDeg - dPitch * 0.85f, -108.0f, -72.0f);
                                    if (Mathf.Abs(diffY) < 0.0008f) break;
                                }
                                ApplyTorsoBase(ref baseHp);
                                handler.SetHumanPose(ref baseHp);
                                MeasureBackProfile(out float bF, out float mF, out float uF);
                                float targetTorsoLow = extendedLegs ? Mathf.Min(bF + ButtSoftSinkM, Mathf.Min(mF, uF + 0.002f)) : Mathf.Min(bF, Mathf.Min(mF, uF));
                                float gButt = bF - targetTorsoLow;
                                float gMid = mF - targetTorsoLow;
                                float gUpper = uF - targetTorsoLow;

                                if (extendedLegs && mLUL_FB_Opt >= 0 && mLLL_St_Opt >= 0)
                                {
                                    // Establish clean leg abduction/twist once at this torso pose
                                    baseHp.bodyPosition += new Vector3(0f, -targetTorsoLow / hScale, 0f);
                                    ApplyTorsoBase(ref baseHp);
                                    handler.SetHumanPose(ref baseHp);
                                    SolveHookLyingLeg(lUpperLeg, lLowerLeg, lFoot, lToes, invRestUL_L, invRestLL_L, restStandFootL, restLocalToesL, thighLenL, shinLenL, -1f, 0.045f, 1.0f);
                                    SolveHookLyingLeg(rUpperLeg, rLowerLeg, rFoot, rToes, invRestUL_R, invRestLL_R, restStandFootR, restLocalToesR, thighLenR, shinLenR, +1f, 0.045f, 1.0f);
                                    HumanPose testHp = default;
                                    handler.GetHumanPose(ref testHp);
                                    if (mLFootUD >= 0) testHp.muscles[mLFootUD] = -0.22f;
                                    if (mRFootUD >= 0) testHp.muscles[mRFootUD] = -0.22f;
                                    if (mLToesUD >= 0) testHp.muscles[mLToesUD] = 0f;
                                    if (mRToesUD >= 0) testHp.muscles[mRToesUD] = 0f;

                                    // Coupled 2-DOF straight-leg solver with strict knee cap (<= 185.0 deg) & bounded soft-tissue contact:
                                    float tUl = testHp.muscles[mLUL_FB_Opt];
                                    float tLl = 1.04f;
                                    for (int ti = 0; ti < 12; ti++)
                                    {
                                        testHp.muscles[mLUL_FB_Opt] = tUl;
                                        if (mRUL_FB_Opt >= 0) testHp.muscles[mRUL_FB_Opt] = tUl;
                                        testHp.muscles[mLLL_St_Opt] = tLl;
                                        if (mRLL_St_Opt >= 0) testHp.muscles[mRLL_St_Opt] = tLl;
                                        handler.SetHumanPose(ref testHp);

                                        MeasureBackProfile(out float tb, out float tm, out float tu);
                                        float tRef = Mathf.Min(tb + ButtSoftSinkM, Mathf.Min(tm + 0.002f, tu + 0.002f));
                                        testHp.bodyPosition += new Vector3(0f, -tRef / hScale, 0f);
                                        handler.SetHumanPose(ref testHp);

                                        MeasureThighProxDistMinY(out float pTh, out float dTh, out float oTh);
                                        float caY = MeasureMinY(calfVerts);
                                        MeasureFootHeelToeMinY(lFootVerts, lFoot, out float hlY, out _, out float ftY);
                                        float signedK = MeasureSignedKneeDeg(lUpperLeg, lLowerLeg, lFoot);

                                        // Target calf at -CalfSoftSinkM (gentle soft-tissue contact) and foot >= -0.002m
                                        float shinErr = Mathf.Min(caY + CalfSoftSinkM, ftY + 0.002f);
                                        float llStep = -llStLiftSign * Mathf.Clamp(shinErr * 3.0f, -0.10f, 0.10f);
                                        if (signedK > 185.0f)
                                            llStep = -llStLiftSign * Mathf.Clamp((signedK - 184.5f) * 0.025f, 0.01f, 0.08f);
                                        bool kneeAtMaxCap = signedK >= 184.6f && (llStep * llStLiftSign > 0f);
                                        if (kneeAtMaxCap) llStep = 0f;
                                        tLl = Mathf.Clamp(tLl + llStep, 0.94f, 1.24f);

                                        // Drive ENTIRE thigh down to y = 0.0mm (prox & dist), backing off if shin exceeds CalfSoftSinkM
                                        float thighErr = Mathf.Min(dTh, pTh + 0.002f);
                                        if (shinErr < -0.0005f && (kneeAtMaxCap || signedK >= 184.2f))
                                            thighErr = Mathf.Min(thighErr, shinErr);
                                        tUl = Mathf.Clamp(tUl + Mathf.Clamp(thighErr * 2.5f, -0.20f, 0.20f), -0.50f, 2.20f);

                                        if (Mathf.Abs(thighErr) < 0.0008f && shinErr >= -0.0012f && shinErr <= 0.0020f && signedK <= 185.2f) break;
                                    }

                                    testHp.muscles[mLUL_FB_Opt] = tUl;
                                    if (mRUL_FB_Opt >= 0) testHp.muscles[mRUL_FB_Opt] = tUl;
                                    testHp.muscles[mLLL_St_Opt] = tLl;
                                    if (mRLL_St_Opt >= 0) testHp.muscles[mRLL_St_Opt] = tLl;
                                    handler.SetHumanPose(ref testHp);
                                    MeasureBackProfile(out float fb, out float fm, out float fu);
                                    float fRef = Mathf.Min(fb + ButtSoftSinkM, Mathf.Min(fm + 0.002f, fu + 0.002f));
                                    testHp.bodyPosition += new Vector3(0f, -fRef / hScale, 0f);
                                    handler.SetHumanPose(ref testHp);
                                    MeasureBackProfile(out fb, out fm, out fu);
                                    MeasureThighProxDistMinY(out float fpTh, out float fdTh, out float foTh);
                                    float fCa = MeasureMinY(calfVerts);
                                    MeasureFootHeelToeMinY(lFootVerts, lFoot, out float fHl, out _, out float fFt);
                                    float fSignedK = MeasureSignedKneeDeg(lUpperLeg, lLowerLeg, lFoot);

                                    float legScore = Mathf.Max(0f, fpTh) * 5200f
                                                   + Mathf.Max(0f, fdTh) * 5200f
                                                   + Mathf.Max(0f, -foTh - 0.003f) * 12000f
                                                   + Mathf.Max(0f, fCa) * 1800f
                                                   + Mathf.Max(0f, -fCa - (CalfSoftSinkM + 0.0015f)) * 18000f
                                                   + Mathf.Max(0f, fHl - 0.015f) * 600f
                                                   + Mathf.Max(0f, -fFt - 0.003f) * 15000f
                                                   + Mathf.Max(0f, 177f - fSignedK) * 18.0f
                                                   + Mathf.Max(0f, fSignedK - 185.2f) * 80.0f;
                                    float score = legScore
                                                + Mathf.Max(0f, fm) * 2400f
                                                + Mathf.Max(0f, fb) * 1400f
                                                + Mathf.Max(0f, -fb - (ButtSoftSinkM + 0.0015f)) * 15000f
                                                + Mathf.Max(0f, fu - 0.002f) * 1600f
                                                + Mathf.Max(0f, -fu - 0.003f) * 15000f
                                                + (Mathf.Abs(curSpineFB) * 2.5f + Mathf.Abs(curChestFB) * 2.5f + Mathf.Abs(curUpperChestFB) * 2.0f);
                                    if (score < bestScore)
                                    {
                                        bestScore = score;
                                        bestSpine = curSpineFB;
                                        bestChest = curChestFB;
                                        bestUpperChest = curUpperChestFB;
                                        bestPitch = supinePitchDeg;
                                        bestExtendedLlSt = tLl;
                                        bestExtendedUlFb = tUl;
                                    }
                                }
                                else
                                {
                                    float score = gMid * 1000f
                                                + Mathf.Max(0f, gButt - 0.002f) * 800f
                                                + Mathf.Max(0f, gUpper - 0.002f) * 800f
                                                + (Mathf.Abs(curSpineFB) * 4.0f + Mathf.Abs(curChestFB) * 5.0f);
                                    if (score < bestScore)
                                    {
                                        bestScore = score;
                                        bestSpine = curSpineFB;
                                        bestChest = curChestFB;
                                        bestUpperChest = curUpperChestFB;
                                        bestPitch = supinePitchDeg;
                                    }
                                }
                            }
                        }
                    }
                    curSpineFB = bestSpine;
                    curChestFB = bestChest;
                    curUpperChestFB = bestUpperChest;
                    supinePitchDeg = bestPitch;
                }

                // 2) Fine-level supine pitch + ground lowest torso point + lift head/hair cleanly off floor
                const float finalButtSoftSink = 0.009f;
                const float finalCalfSoftSink = 0.010f;
                for (int iter = 0; iter < 6; iter++)
                {
                    ApplyTorsoBase(ref baseHp);
                    handler.SetHumanPose(ref baseHp);
                    MeasureBackProfile(out buttMinY, out midBackMinY, out backMinY);
                    if (iter < 4)
                    {
                        float spanZ = Mathf.Max(0.15f, hipsT.position.z - chestT.position.z);
                        float targetButtY = extendedLegs ? -finalButtSoftSink : 0f;
                        float diffY = backMinY - (buttMinY - targetButtY);
                        float deltaPitch = Mathf.Clamp(Mathf.Atan2(diffY, spanZ) * Mathf.Rad2Deg, -6.0f, 6.0f);
                        supinePitchDeg = Mathf.Clamp(supinePitchDeg - deltaPitch * 0.85f, -108.0f, -72.0f);
                    }

                    ApplyTorsoBase(ref baseHp);
                    handler.SetHumanPose(ref baseHp);
                    MeasureBackProfile(out buttMinY, out midBackMinY, out backMinY);
                    float torsoLowestY = extendedLegs
                        ? Mathf.Min(buttMinY + finalButtSoftSink, Mathf.Min(midBackMinY + 0.002f, backMinY + 0.002f))
                        : Mathf.Min(buttMinY, Mathf.Min(midBackMinY, backMinY));
                    baseHp.bodyPosition += new Vector3(0f, -torsoLowestY / hScale, 0f);

                    // Gently bend neck UPWARD so Face + HairBase + rigid upper hair clear y = 0 (+14mm clearance!)
                    ApplyTorsoBase(ref baseHp);
                    handler.SetHumanPose(ref baseHp);
                    MeasureHeadAndHairMinY(out faceMinY, out hairSkullMinY, out hairAllMinY);
                    float headClearTarget = 0.014f;
                    float worstHeadY = Mathf.Min(faceMinY, hairSkullMinY);
                    if (worstHeadY < headClearTarget)
                    {
                        float liftNod = Mathf.Clamp((headClearTarget - worstHeadY) * 8.0f, 0.04f, 0.35f);
                        curNeckNod = Mathf.Clamp(curNeckNod + headLiftSign * liftNod * 0.60f, -0.95f, 0.95f);
                        curHeadNod = Mathf.Clamp(curHeadNod + headLiftSign * liftNod * 0.40f, -0.95f, 0.95f);
                    }
                }
                // Final ground & head measure
                ApplyTorsoBase(ref baseHp);
                handler.SetHumanPose(ref baseHp);
                MeasureBackProfile(out buttMinY, out midBackMinY, out backMinY);
                MeasureHeadAndHairMinY(out faceMinY, out hairSkullMinY, out hairAllMinY);

                // Solve analytical 2-bone hook-lying leg IK (lightly bent knees + BOTH heels and toes flat on floor!)
                float effectiveKneeFlexDeg = kneeFlexDeg;
                void SolveHookLyingLeg(
                    Transform upperLeg, Transform lowerLeg, Transform foot, Transform toes,
                    Quaternion invRestUL, Quaternion invRestLL, Quaternion restFoot, Quaternion restLocalToes,
                    float L1, float L2, float sideSign, float ankleTargetY, float flexDeg)
                {
                    Vector3 hipPos = upperLeg.position;
                    float interiorKneeRad = Mathf.Clamp(180f - flexDeg, 50f, 178f) * Mathf.Deg2Rad;
                    float targetDist = Mathf.Sqrt(Mathf.Max(1e-4f, L1 * L1 + L2 * L2 - 2f * L1 * L2 * Mathf.Cos(interiorKneeRad)));
                    float maxDistFactor = flexDeg <= 15f ? 0.999f : 0.96f;
                    targetDist = Mathf.Clamp(targetDist, Mathf.Abs(L1 - L2) + 0.06f, (L1 + L2) * maxDistFactor);

                    float footX = sideSign * legSpreadX;
                    float dx = footX - hipPos.x;
                    float dy = ankleTargetY - hipPos.y;
                    float dzSq = Mathf.Max(0.01f, targetDist * targetDist - dx * dx - dy * dy);
                    Vector3 ankleTarget = new Vector3(footX, ankleTargetY, hipPos.z + Mathf.Sqrt(dzSq));

                    Vector3 toAnkle = ankleTarget - hipPos;
                    float d = Mathf.Clamp(toAnkle.magnitude, Mathf.Abs(L1 - L2) + 0.02f, (L1 + L2) * 0.995f);
                    Vector3 dir = toAnkle.normalized;

                    // Upward + gentle outward knee pole
                    Vector3 rawPole = new Vector3(sideSign * Mathf.Clamp((kneeOutwardX - legSpreadX) * 2.5f + 0.08f, 0.0f, 0.35f), 1.0f, 0.0f).normalized;
                    Vector3 bendDir = Vector3.ProjectOnPlane(rawPole, dir);
                    if (bendDir.sqrMagnitude < 1e-5f) bendDir = Vector3.up;
                    bendDir.Normalize();

                    float cosA = Mathf.Clamp((L1 * L1 + d * d - L2 * L2) / (2f * L1 * d), -1f, 1f);
                    float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
                    Vector3 kneePos = hipPos + dir * (L1 * cosA) + bendDir * (L1 * sinA);

                    Vector3 uDown = (kneePos - hipPos).normalized;
                    Vector3 uRight = Vector3.Cross(bendDir, uDown);
                    if (uRight.sqrMagnitude < 1e-5f) uRight = Vector3.right;
                    uRight.Normalize();
                    Vector3 uFwd = Vector3.Cross(uDown, uRight).normalized;
                    upperLeg.rotation = Quaternion.LookRotation(uFwd, -uDown) * invRestUL;

                    Vector3 actualKneePos = lowerLeg.position;
                    Vector3 sDown = (ankleTarget - actualKneePos).normalized;
                    Vector3 sRight = Vector3.Cross(bendDir, sDown);
                    if (sRight.sqrMagnitude < 1e-5f) sRight = Vector3.right;
                    sRight.Normalize();
                    Vector3 sFwd = Vector3.Cross(sDown, sRight).normalized;
                    lowerLeg.rotation = Quaternion.LookRotation(sFwd, -sDown) * invRestLL;

                    foot.rotation = Quaternion.AngleAxis(sideSign * toeOutDeg, Vector3.up) * restFoot;
                    if (toes != null) toes.rotation = foot.rotation * restLocalToes;
                }

                // Solve legs:
                //  - extendedLegs=true: natural straight supine legs resting flat on floor (heels/calves at y = 0.0mm, relaxed ankles)
                //  - extendedLegs=false: hook-lying bent knees with BOTH heels and toes flat on floor
                float ankleTargetYL = soleThick;
                float ankleTargetYR = soleThick;
                float footUdBiasL = 0f, footUdBiasR = 0f;
                HumanPose fixedLowerHp = default;
                float finalLHeelY = 0f, finalLToeY = 0f, finalRHeelY = 0f, finalRToeY = 0f;
                float footUdSign = 1f;
                bool footSignProbed = false;

                if (extendedLegs)
                {
                    int mLUL_FB = FindMuscle("Left Upper Leg Front-Back");
                    int mRUL_FB = FindMuscle("Right Upper Leg Front-Back");
                    int mLLL_St = FindMuscle("Left Lower Leg Stretch");
                    int mRLL_St = FindMuscle("Right Lower Leg Stretch");
                    effectiveKneeFlexDeg = 1.0f;
                    // Start from SolveHookLyingLeg to establish exact hip abduction/rotation, then straighten knees (LLSt=1.0)
                    // and extend Upper Leg Front-Back smoothly beyond +1.0 so thighs, calves, AND heels rest flat on y = 0.0mm!
                    ApplyTorsoBase(ref baseHp);
                    handler.SetHumanPose(ref baseHp);
                    SolveHookLyingLeg(lUpperLeg, lLowerLeg, lFoot, lToes, invRestUL_L, invRestLL_L, restStandFootL, restLocalToesL, thighLenL, shinLenL, -1f, 0.045f, effectiveKneeFlexDeg);
                    SolveHookLyingLeg(rUpperLeg, rLowerLeg, rFoot, rToes, invRestUL_R, invRestLL_R, restStandFootR, restLocalToesR, thighLenR, shinLenR, +1f, 0.045f, effectiveKneeFlexDeg);
                    handler.GetHumanPose(ref fixedLowerHp);

                    // Use optimal joint-solved straight knee stretch (bestExtendedLlSt) + UlFb so ENTIRE thigh (proximal + distal)
                    // AND calf AND heel rest flat on y = 0.0mm!
                    if (mLLL_St >= 0) fixedLowerHp.muscles[mLLL_St] = bestExtendedLlSt;
                    if (mRLL_St >= 0) fixedLowerHp.muscles[mRLL_St] = bestExtendedLlSt;
                    if (mLFootUD >= 0) fixedLowerHp.muscles[mLFootUD] = -0.22f;
                    if (mRFootUD >= 0) fixedLowerHp.muscles[mRFootUD] = -0.22f;
                    if (mLToesUD >= 0) fixedLowerHp.muscles[mLToesUD] = 0f;
                    if (mRToesUD >= 0) fixedLowerHp.muscles[mRToesUD] = 0f;

                    float curUlFb = bestExtendedUlFb;
                    float curLlSt = bestExtendedLlSt;
                    for (int legIter = 0; legIter < 18; legIter++)
                    {
                        if (mLUL_FB >= 0) fixedLowerHp.muscles[mLUL_FB] = curUlFb;
                        if (mRUL_FB >= 0) fixedLowerHp.muscles[mRUL_FB] = curUlFb;
                        if (mLLL_St >= 0) fixedLowerHp.muscles[mLLL_St] = curLlSt;
                        if (mRLL_St >= 0) fixedLowerHp.muscles[mRLL_St] = curLlSt;
                        handler.SetHumanPose(ref fixedLowerHp);

                        // Keep torso grounded with bounded ButtSoftSink (compensate COM shift from extending legs)
                        MeasureBackProfile(out float bY2, out float mY2, out float uY2);
                        float tLow = Mathf.Min(bY2 + finalButtSoftSink, Mathf.Min(mY2 + 0.002f, uY2 + 0.002f));
                        fixedLowerHp.bodyPosition += new Vector3(0f, -tLow / hScale, 0f);
                        handler.SetHumanPose(ref fixedLowerHp);

                        MeasureThighProxDistMinY(out float pTh, out float dTh, out float thighMin);
                        float calfMin = MeasureMinY(calfVerts);
                        MeasureFootHeelToeMinY(lFootVerts, lFoot, out finalLHeelY, out finalLToeY, out float lFootMin);
                        MeasureFootHeelToeMinY(rFootVerts, rFoot, out finalRHeelY, out finalRToeY, out float rFootMin);
                        float signedK = MeasureSignedKneeDeg(lUpperLeg, lLowerLeg, lFoot);

                        float shinErr = Mathf.Min(calfMin + finalCalfSoftSink, Mathf.Min(lFootMin + 0.002f, rFootMin + 0.002f));
                        float llStep = -llStLiftSign * Mathf.Clamp(shinErr * 3.0f, -0.10f, 0.10f);
                        if (signedK > 185.0f)
                            llStep = -llStLiftSign * Mathf.Clamp((signedK - 184.5f) * 0.025f, 0.01f, 0.08f);
                        bool kneeAtMaxCap = signedK >= 184.6f && (llStep * llStLiftSign > 0f);
                        if (kneeAtMaxCap) llStep = 0f;
                        curLlSt = Mathf.Clamp(curLlSt + llStep, 0.94f, 1.24f);

                        float thighErr = Mathf.Min(dTh, pTh + 0.002f);
                        if (shinErr < -0.0005f && (kneeAtMaxCap || signedK >= 184.2f))
                            thighErr = Mathf.Min(thighErr, shinErr);
                        curUlFb = Mathf.Clamp(curUlFb + Mathf.Clamp(thighErr * 2.5f, -0.18f, 0.18f), -0.50f, 2.20f);

                        if (Mathf.Abs(thighErr) < 0.0006f && shinErr >= -0.0012f && shinErr <= 0.0018f && signedK <= 185.2f) break;
                    }
                    if (mLUL_FB >= 0) fixedLowerHp.muscles[mLUL_FB] = curUlFb;
                    if (mRUL_FB >= 0) fixedLowerHp.muscles[mRUL_FB] = curUlFb;
                    if (mLLL_St >= 0) fixedLowerHp.muscles[mLLL_St] = curLlSt;
                    if (mRLL_St >= 0) fixedLowerHp.muscles[mRLL_St] = curLlSt;
                    handler.SetHumanPose(ref fixedLowerHp);
                    MeasureBackProfile(out buttMinY, out midBackMinY, out backMinY);
                    float finalTorsoLow = Mathf.Min(buttMinY + finalButtSoftSink, Mathf.Min(midBackMinY + 0.002f, backMinY + 0.002f));
                    fixedLowerHp.bodyPosition += new Vector3(0f, -finalTorsoLow / hScale, 0f);
                    handler.SetHumanPose(ref fixedLowerHp);
                    MeasureBackProfile(out buttMinY, out midBackMinY, out backMinY);
                    MeasureThighProxDistMinY(out float finalProxThY, out float finalDistThY, out float finalThighY);
                    float finalCalfY = MeasureMinY(calfVerts);
                    float finalSignedK = MeasureSignedKneeDeg(lUpperLeg, lLowerLeg, lFoot);
                    MeasureFootHeelToeMinY(lFootVerts, lFoot, out finalLHeelY, out finalLToeY, out _);
                    MeasureFootHeelToeMinY(rFootVerts, rFoot, out finalRHeelY, out finalRToeY, out _);

                    // Measure exact 6-zone leg posterior profile (Q1..Q4 along thigh, U/L calf) for ground-truth anatomy diagnostics
                    float thQ1 = 999f, thQ2 = 999f, thQ3 = 999f, thQ4 = 999f, caUp = 999f, caLo = 999f, calfMinT = 0f;
                    {
                        bodySmr.BakeMesh(bakeMesh);
                        var vv = bakeMesh.vertices;
                        var l2w = bodySmr.transform.localToWorldMatrix;
                        float zH = 0.5f * (lUpperLeg.position.z + rUpperLeg.position.z);
                        float zK = 0.5f * (lLowerLeg.position.z + rLowerLeg.position.z);
                        float zF = 0.5f * (lFoot.position.z + rFoot.position.z);
                        for (int i = 0; i < thighVerts.Count; i++)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(vv[thighVerts[i]]);
                            float t = (wp.z - zH) / Mathf.Max(0.05f, zK - zH);
                            if (t < 0.25f) { if (wp.y < thQ1) thQ1 = wp.y; }
                            else if (t < 0.50f) { if (wp.y < thQ2) thQ2 = wp.y; }
                            else if (t < 0.75f) { if (wp.y < thQ3) thQ3 = wp.y; }
                            else { if (wp.y < thQ4) thQ4 = wp.y; }
                        }
                        float caMinAll = 999f;
                        for (int i = 0; i < calfVerts.Count; i++)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(vv[calfVerts[i]]);
                            float t = (wp.z - zK) / Mathf.Max(0.05f, zF - zK);
                            if (t < 0.50f) { if (wp.y < caUp) caUp = wp.y; }
                            else { if (wp.y < caLo) caLo = wp.y; }
                            if (wp.y < caMinAll) { caMinAll = wp.y; calfMinT = t; }
                        }
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SUPINE_EXTENDED_LEGS: UlFb={0:F3} LLSt={1:F3} SignedKnee={2:F1}deg UpperChestFB={3:F2} ThighQ=({4:F1},{5:F1},{6:F1},{7:F1})mm Calf(Up={8:F1},Lo={9:F1},minT={10:F2})mm HeelMinY=({11:F1},{12:F1})mm LegBoneY=(Hip={13:F3},Knee={14:F3},Foot={15:F3}) LegZ=(H={16:F3},K={17:F3},F={18:F3})",
                        curUlFb, curLlSt, finalSignedK, curUpperChestFB,
                        thQ1 * 1000f, thQ2 * 1000f, thQ3 * 1000f, thQ4 * 1000f,
                        caUp * 1000f, caLo * 1000f, calfMinT, finalLHeelY * 1000f, finalRHeelY * 1000f,
                        lUpperLeg.position.y, lLowerLeg.position.y, lFoot.position.y,
                        lUpperLeg.position.z, lLowerLeg.position.z, lFoot.position.z));
                }
                else
                for (int flexTry = 0; flexTry < 5; flexTry++)
                {
                    footUdBiasL = 0f;
                    footUdBiasR = 0f;
                    ankleTargetYL = soleThick;
                    ankleTargetYR = soleThick;

                    for (int legIter = 0; legIter < 10; legIter++)
                    {
                        ApplyTorsoBase(ref baseHp);
                        handler.SetHumanPose(ref baseHp);
                        SolveHookLyingLeg(lUpperLeg, lLowerLeg, lFoot, lToes, invRestUL_L, invRestLL_L, restStandFootL, restLocalToesL, thighLenL, shinLenL, -1f, ankleTargetYL, effectiveKneeFlexDeg);
                        SolveHookLyingLeg(rUpperLeg, rLowerLeg, rFoot, rToes, invRestUL_R, invRestLL_R, restStandFootR, restLocalToesR, thighLenR, shinLenR, +1f, ankleTargetYR, effectiveKneeFlexDeg);
                        handler.GetHumanPose(ref fixedLowerHp);

                        if (mLToesUD >= 0) fixedLowerHp.muscles[mLToesUD] = 0f;
                        if (mRToesUD >= 0) fixedLowerHp.muscles[mRToesUD] = 0f;

                        if (!footSignProbed && mLFootUD >= 0)
                        {
                            handler.SetHumanPose(ref fixedLowerHp);
                            MeasureFootHeelToeMinY(lFootVerts, lFoot, out float h0, out float t0, out _);
                            float baseUd = fixedLowerHp.muscles[mLFootUD];
                            float probeDelta = baseUd > 0.5f ? -0.25f : 0.25f;
                            fixedLowerHp.muscles[mLFootUD] = Mathf.Clamp(baseUd + probeDelta, -1f, 1f);
                            handler.SetHumanPose(ref fixedLowerHp);
                            MeasureFootHeelToeMinY(lFootVerts, lFoot, out float h1, out float t1, out _);
                            // We want sign that REDUCES (heelY - toeY) (lowers heel relative to toe)
                            float dDiff = (h1 - t1) - (h0 - t0);
                            footUdSign = (dDiff / probeDelta < 0f) ? 1f : -1f;
                            fixedLowerHp.muscles[mLFootUD] = baseUd;
                            footSignProbed = true;
                        }

                        if (mLFootUD >= 0) fixedLowerHp.muscles[mLFootUD] = Mathf.Clamp(fixedLowerHp.muscles[mLFootUD] + footUdBiasL, -0.98f, 0.98f);
                        if (mRFootUD >= 0) fixedLowerHp.muscles[mRFootUD] = Mathf.Clamp(fixedLowerHp.muscles[mRFootUD] + footUdBiasR, -0.98f, 0.98f);
                        handler.SetHumanPose(ref fixedLowerHp);

                        MeasureFootHeelToeMinY(lFootVerts, lFoot, out finalLHeelY, out finalLToeY, out float lSoleY);
                        MeasureFootHeelToeMinY(rFootVerts, rFoot, out finalRHeelY, out finalRToeY, out float rSoleY);

                        // Adjust ankle tilt so heelY == toeY
                        float tiltErrL = finalLHeelY - finalLToeY;
                        float tiltErrR = finalRHeelY - finalRToeY;
                        footUdBiasL = Mathf.Clamp(footUdBiasL + footUdSign * Mathf.Clamp(tiltErrL * 12.0f, -0.35f, 0.35f), -1.8f, 1.8f);
                        footUdBiasR = Mathf.Clamp(footUdBiasR + footUdSign * Mathf.Clamp(tiltErrR * 12.0f, -0.35f, 0.35f), -1.8f, 1.8f);

                        // Ground lowest point of heel/toe directly onto y = 0.000m!
                        float lowL = Mathf.Min(finalLHeelY, finalLToeY);
                        float lowR = Mathf.Min(finalRHeelY, finalRToeY);
                        ankleTargetYL -= lowL * 0.90f;
                        ankleTargetYR -= lowR * 0.90f;
                    }

                    // Check if both heels and toes are flat (within 3mm of each other) and grounded;
                    // ONLY increase knee flexion if ankle muscle actually saturated (>= 0.94) while heel is still higher than toe!
                    float maxTiltDiff = Mathf.Max(Mathf.Abs(finalLHeelY - finalLToeY), Mathf.Abs(finalRHeelY - finalRToeY));
                    float maxFootUdAbs = Mathf.Max(
                        mLFootUD >= 0 ? Mathf.Abs(fixedLowerHp.muscles[mLFootUD]) : 0f,
                        mRFootUD >= 0 ? Mathf.Abs(fixedLowerHp.muscles[mRFootUD]) : 0f);
                    if (maxTiltDiff <= 0.003f || maxFootUdAbs < 0.94f || effectiveKneeFlexDeg >= 112f)
                        break;
                    effectiveKneeFlexDeg = Mathf.Min(112f, effectiveKneeFlexDeg + 7.0f);
                }

                // Finalize fixedLowerHp with exact refined ankle & sole grounding
                handler.SetHumanPose(ref fixedLowerHp);
                MeasureFootHeelToeMinY(lFootVerts, lFoot, out finalLHeelY, out finalLToeY, out float finalLSoleMinY);
                MeasureFootHeelToeMinY(rFootVerts, rFoot, out finalRHeelY, out finalRToeY, out float finalRSoleMinY);
                MeasureHeadAndHairMinY(out faceMinY, out hairSkullMinY, out hairAllMinY);

                Vector3 lockedHipsWorldPos = hipsT.position;
                Quaternion lockedHipsWorldRot = hipsT.rotation;
                Vector3 lockedLFootWorldPos = lFoot.position;
                Vector3 lockedRFootWorldPos = rFoot.position;
                Quaternion lockedLFootWorldRot = lFoot.rotation;
                Quaternion lockedRFootWorldRot = rFoot.rotation;

                float finalKneeDegL = Vector3.Angle(lUpperLeg.position - lLowerLeg.position, lFoot.position - lLowerLeg.position);
                float finalKneeDegR = Vector3.Angle(rUpperLeg.position - rLowerLeg.position, rFoot.position - rLowerLeg.position);
                float finalFootUdL = mLFootUD >= 0 ? fixedLowerHp.muscles[mLFootUD] : 0f;
                float finalFootUdR = mRFootUD >= 0 ? fixedLowerHp.muscles[mRFootUD] : 0f;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "SUPINE_POSE_CALIB: Pitch={0:F2}deg SpineFB={1:F3} ChestFB={2:F3} NeckNod={3:F3} HeadNod={4:F3} | Back(Butt={5:F1},Mid={6:F1},Upper={7:F1})mm BoneY(Hips={8:F3},Spine={9:F3},Chest={10:F3}) | Head(Face={11:F1},HairSkull={12:F1},HairAll={13:F1})mm | Feet(LHeel={14:F1},LToe={15:F1},RHeel={16:F1},RToe={17:F1})mm FootUD=({18:F2},{19:F2}) KneeIntDeg=({20:F1},{21:F1}) EffFlex={22:F1}",
                    supinePitchDeg, curSpineFB, curChestFB, curNeckNod, curHeadNod,
                    buttMinY * 1000f, midBackMinY * 1000f, backMinY * 1000f,
                    hipsT.position.y, spineT.position.y, chestT.position.y,
                    faceMinY * 1000f, hairSkullMinY * 1000f, hairAllMinY * 1000f,
                    finalLHeelY * 1000f, finalLToeY * 1000f, finalRHeelY * 1000f, finalRToeY * 1000f,
                    finalFootUdL, finalFootUdR, finalKneeDegL, finalKneeDegR, effectiveKneeFlexDeg));

                // 3. Process each source clip pair -> derive seamless closed-loop supine .anim + FootIK sync + verify
                var resultClips = new List<string>();
                for (int pi = 0; pi < pairEntries.Count; pi++)
                {
                    string srcPath = pairEntries[pi].srcPath;
                    string outName = pairEntries[pi].outName;
                    string outPath = $"{outputFolder.TrimEnd('/')}/{outName}.anim";

                    AnimationClip outClip;
                    if (!diagnoseOnly)
                    {
                        var srcClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(srcPath);
                        if (srcClip == null)
                            throw new FileNotFoundException($"Source clip not found: {srcPath}");

                        float fps = Mathf.Max(15f, srcClip.frameRate);
                        int numFrames = Mathf.Max(2, Mathf.RoundToInt(srcClip.length * fps));
                        float dt = 1f / fps;

                        // Sample source clip HumanPoses
                        var srcPoses = new HumanPose[numFrames + 1];
                        var gSrc = PlayableGraph.Create("SampleSupineSrc");
                        try
                        {
                            gSrc.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                            var oSrc = AnimationPlayableOutput.Create(gSrc, "Anim", animator);
                            var pSrc = AnimationClipPlayable.Create(gSrc, srcClip);
                            pSrc.SetApplyFootIK(false);
                            pSrc.SetApplyPlayableIK(false);
                            oSrc.SetSourcePlayable(pSrc);
                            gSrc.Play();

                            for (int f = 0; f < numFrames; f++)
                            {
                                pSrc.SetTime(f * dt);
                                gSrc.Evaluate(0f);
                                HumanPose hp = default;
                                handler.GetHumanPose(ref hp);
                                srcPoses[f] = new HumanPose
                                {
                                    bodyPosition = hp.bodyPosition,
                                    bodyRotation = hp.bodyRotation,
                                    muscles = (float[])hp.muscles.Clone()
                                };
                            }
                            srcPoses[numFrames] = new HumanPose
                            {
                                bodyPosition = srcPoses[0].bodyPosition,
                                bodyRotation = srcPoses[0].bodyRotation,
                                muscles = (float[])srcPoses[0].muscles.Clone()
                            };
                        }
                        finally
                        {
                            if (gSrc.IsValid()) gSrc.Destroy();
                        }

                        // Build combined frames: 100% fixed supine lower/torso (with COM-compensated RootT so Hips/Back/Feet have 0.000mm drift!)
                        // + source upper-body arm/hand muscles + empirically-signed elbow floor clearance
                        var combinedMuscles = new float[muscleCount][];
                        for (int m = 0; m < muscleCount; m++) combinedMuscles[m] = new float[numFrames + 1];
                        var combinedRootPos = new Vector3[numFrames + 1];

                        float minElbowYBefore = float.MaxValue;
                        float minElbowYAfter = float.MaxValue;
                        float minArmSkinY = float.MaxValue;
                        float elbowBoneFloorY = 0.044f + armFloorClearM;
                        float maxArmFbLift = 0f;

                        // Empirically probe d(elbowY)/d(Arm Front-Back) sign at frame 0 so we ALWAYS lift upward (+Y)
                        float armFbSign = 1f;
                        if (mLArmFB >= 0 && lLowerArm != null)
                        {
                            HumanPose probeHp = new HumanPose
                            {
                                bodyPosition = fixedLowerHp.bodyPosition,
                                bodyRotation = fixedLowerHp.bodyRotation,
                                muscles = (float[])fixedLowerHp.muscles.Clone()
                            };
                            for (int m = 0; m < muscleCount; m++)
                                if (IsUpperArmOrHandMuscle(muscleNames[m])) probeHp.muscles[m] = srcPoses[0].muscles[m];
                            handler.SetHumanPose(ref probeHp);
                            float y0 = lLowerArm.position.y;
                            probeHp.muscles[mLArmFB] = Mathf.Clamp(probeHp.muscles[mLArmFB] + 0.15f, -1f, 1f);
                            handler.SetHumanPose(ref probeHp);
                            float yPlus = lLowerArm.position.y;
                            armFbSign = (yPlus >= y0) ? 1f : -1f;
                        }

                        // First pass: check worst elbow dip across loop (after Hips lock) to compute uniform gentle lift
                        float reqLiftL = 0f, reqLiftR = 0f;
                        for (int f = 0; f < numFrames; f++)
                        {
                            HumanPose frameHp = new HumanPose
                            {
                                bodyPosition = fixedLowerHp.bodyPosition,
                                bodyRotation = fixedLowerHp.bodyRotation,
                                muscles = (float[])fixedLowerHp.muscles.Clone()
                            };
                            for (int m = 0; m < muscleCount; m++)
                            {
                                if (IsUpperArmOrHandMuscle(muscleNames[m]))
                                    frameHp.muscles[m] = srcPoses[f].muscles[m];
                            }
                            handler.SetHumanPose(ref frameHp);
                            frameHp.bodyPosition += (lockedHipsWorldPos - hipsT.position) / hScale;
                            handler.SetHumanPose(ref frameHp);
                            if (lLowerArm != null)
                            {
                                minElbowYBefore = Mathf.Min(minElbowYBefore, lLowerArm.position.y);
                                float defL = elbowBoneFloorY - lLowerArm.position.y;
                                if (defL > reqLiftL) reqLiftL = defL;
                            }
                            if (rLowerArm != null)
                            {
                                minElbowYBefore = Mathf.Min(minElbowYBefore, rLowerArm.position.y);
                                float defR = elbowBoneFloorY - rLowerArm.position.y;
                                if (defR > reqLiftR) reqLiftR = defR;
                            }
                        }

                        float uniformLift = Mathf.Max(reqLiftL, reqLiftR);
                        float armFbBoost = uniformLift > 1e-4f ? armFbSign * Mathf.Clamp(uniformLift * 2.6f, 0f, 0.30f) : 0f;
                        float shFbBoost = uniformLift > 1e-4f ? armFbSign * Mathf.Clamp(uniformLift * 0.9f, 0f, 0.12f) : 0f;
                        maxArmFbLift = armFbBoost;

                        for (int f = 0; f <= numFrames; f++)
                        {
                            int sf = (f == numFrames) ? 0 : f;
                            HumanPose frameHp = new HumanPose
                            {
                                bodyPosition = fixedLowerHp.bodyPosition,
                                bodyRotation = fixedLowerHp.bodyRotation,
                                muscles = (float[])fixedLowerHp.muscles.Clone()
                            };
                            for (int m = 0; m < muscleCount; m++)
                            {
                                if (IsUpperArmOrHandMuscle(muscleNames[m]))
                                    frameHp.muscles[m] = srcPoses[sf].muscles[m];
                            }
                            if (Mathf.Abs(armFbBoost) > 1e-4f)
                            {
                                if (mLArmFB >= 0) frameHp.muscles[mLArmFB] = Mathf.Clamp(frameHp.muscles[mLArmFB] + armFbBoost, -1f, 1f);
                                if (mRArmFB >= 0) frameHp.muscles[mRArmFB] = Mathf.Clamp(frameHp.muscles[mRArmFB] + armFbBoost, -1f, 1f);
                                if (mLShFB >= 0) frameHp.muscles[mLShFB] = Mathf.Clamp(frameHp.muscles[mLShFB] + shFbBoost, -1f, 1f);
                                if (mRShFB >= 0) frameHp.muscles[mRShFB] = Mathf.Clamp(frameHp.muscles[mRShFB] + shFbBoost, -1f, 1f);
                            }

                            // Closed-loop Hips-lock (2 iterations): eliminates whole-body COM shift from moving arms!
                            for (int hIter = 0; hIter < 2; hIter++)
                            {
                                handler.SetHumanPose(ref frameHp);
                                frameHp.bodyPosition += (lockedHipsWorldPos - hipsT.position) / hScale;
                            }
                            handler.SetHumanPose(ref frameHp);

                            combinedRootPos[f] = frameHp.bodyPosition;
                            if (f < numFrames)
                            {
                                if (lLowerArm != null) minElbowYAfter = Mathf.Min(minElbowYAfter, lLowerArm.position.y);
                                if (rLowerArm != null) minElbowYAfter = Mathf.Min(minElbowYAfter, rLowerArm.position.y);
                                if (f % 4 == 0)
                                    minArmSkinY = Mathf.Min(minArmSkinY, MeasureMinY(armVerts));
                            }

                            for (int m = 0; m < muscleCount; m++)
                                combinedMuscles[m][f] = frameHp.muscles[m];
                        }
                        combinedRootPos[numFrames] = combinedRootPos[0];

                        // Write AnimationClip
                        outClip = new AnimationClip { name = outName, frameRate = fps };
                        float[] times = new float[numFrames + 1];
                        for (int f = 0; f <= numFrames; f++) times[f] = f * dt;

                        void WriteConstCurve(string prop, float val)
                        {
                            var b = EditorCurveBinding.FloatCurve("", typeof(Animator), prop);
                            var ks = new Keyframe[numFrames + 1];
                            for (int f = 0; f <= numFrames; f++) ks[f] = new Keyframe(times[f], val);
                            SetSmoothCurve(outClip, b, ks);
                        }
                        void WriteArrayCurve(string prop, Func<int, float> getter)
                        {
                            var b = EditorCurveBinding.FloatCurve("", typeof(Animator), prop);
                            var ks = new Keyframe[numFrames + 1];
                            for (int f = 0; f <= numFrames; f++) ks[f] = new Keyframe(times[f], getter(f));
                            SetSmoothCurve(outClip, b, ks);
                        }

                        WriteArrayCurve("RootT.x", f => combinedRootPos[f].x);
                        WriteArrayCurve("RootT.y", f => combinedRootPos[f].y);
                        WriteArrayCurve("RootT.z", f => combinedRootPos[f].z);
                        WriteConstCurve("RootQ.x", fixedLowerHp.bodyRotation.x);
                        WriteConstCurve("RootQ.y", fixedLowerHp.bodyRotation.y);
                        WriteConstCurve("RootQ.z", fixedLowerHp.bodyRotation.z);
                        WriteConstCurve("RootQ.w", fixedLowerHp.bodyRotation.w);

                        for (int m = 0; m < muscleCount; m++)
                        {
                            var b = EditorCurveBinding.FloatCurve("", typeof(Animator), muscleNames[m]);
                            var ks = new Keyframe[numFrames + 1];
                            for (int f = 0; f <= numFrames; f++) ks[f] = new Keyframe(times[f], combinedMuscles[m][f]);
                            SetSmoothCurve(outClip, b, ks);
                        }

                        var settings = AnimationUtility.GetAnimationClipSettings(outClip);
                        settings.loopTime = true;
                        settings.loopBlend = true;
                        settings.keepOriginalOrientation = true;
                        settings.keepOriginalPositionY = true;
                        settings.keepOriginalPositionXZ = true;
                        settings.heightFromFeet = false;
                        AnimationUtility.SetAnimationClipSettings(outClip, settings);

                        // Closed-loop PlayableGraph Hips-Rotation + Hips-Position Lock (3 iterations):
                        // Eliminates whole-body average-orientation & COM shift from moving arms/shoulders -> 0.000mm BodyDrift & FootDrift!
                        var combinedRootRot = new Quaternion[numFrames + 1];
                        for (int f = 0; f <= numFrames; f++) combinedRootRot[f] = fixedLowerHp.bodyRotation;

                        for (int hLockIter = 0; hLockIter < 3; hLockIter++)
                        {
                            var gLock = PlayableGraph.Create("SupineHipsLock");
                            try
                            {
                                gLock.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                                var oLock = AnimationPlayableOutput.Create(gLock, "Anim", animator);
                                var pLock = AnimationClipPlayable.Create(gLock, outClip);
                                pLock.SetApplyFootIK(false);
                                pLock.SetApplyPlayableIK(false);
                                oLock.SetSourcePlayable(pLock);
                                gLock.Play();
                                for (int f = 0; f < numFrames; f++)
                                {
                                    pLock.SetTime(f * dt);
                                    gLock.Evaluate(0f);
                                    Quaternion corrQ = lockedHipsWorldRot * Quaternion.Inverse(hipsT.rotation);
                                    combinedRootRot[f] = (corrQ * combinedRootRot[f]).normalized;
                                    if (f > 0 && Quaternion.Dot(combinedRootRot[f], combinedRootRot[f - 1]) < 0f)
                                        combinedRootRot[f] = new Quaternion(-combinedRootRot[f].x, -combinedRootRot[f].y, -combinedRootRot[f].z, -combinedRootRot[f].w);
                                }
                                combinedRootRot[numFrames] = combinedRootRot[0];
                            }
                            finally { if (gLock.IsValid()) gLock.Destroy(); }

                            WriteArrayCurve("RootQ.x", f => combinedRootRot[f].x);
                            WriteArrayCurve("RootQ.y", f => combinedRootRot[f].y);
                            WriteArrayCurve("RootQ.z", f => combinedRootRot[f].z);
                            WriteArrayCurve("RootQ.w", f => combinedRootRot[f].w);

                            var gPos = PlayableGraph.Create("SupineHipsPosLock");
                            try
                            {
                                gPos.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                                var oPos = AnimationPlayableOutput.Create(gPos, "Anim", animator);
                                var pPos = AnimationClipPlayable.Create(gPos, outClip);
                                pPos.SetApplyFootIK(false);
                                pPos.SetApplyPlayableIK(false);
                                oPos.SetSourcePlayable(pPos);
                                gPos.Play();
                                for (int f = 0; f < numFrames; f++)
                                {
                                    pPos.SetTime(f * dt);
                                    gPos.Evaluate(0f);
                                    combinedRootPos[f] += (lockedHipsWorldPos - hipsT.position) / hScale;
                                }
                                combinedRootPos[numFrames] = combinedRootPos[0];
                            }
                            finally { if (gPos.IsValid()) gPos.Destroy(); }

                            WriteArrayCurve("RootT.x", f => combinedRootPos[f].x);
                            WriteArrayCurve("RootT.y", f => combinedRootPos[f].y);
                            WriteArrayCurve("RootT.z", f => combinedRootPos[f].z);
                        }

                        // Closed-loop exact per-frame FootIK synchronization in bodyRotation-local space (invB)!
                        var fkLFPos = new Vector3[numFrames + 1];
                        var fkRFPos = new Vector3[numFrames + 1];
                        var fkLFRot = new Quaternion[numFrames + 1];
                        var fkRFRot = new Quaternion[numFrames + 1];
                        var gFk = PlayableGraph.Create("SupineFootFK");
                        try
                        {
                            gFk.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                            var oFk = AnimationPlayableOutput.Create(gFk, "Anim", animator);
                            var pFk = AnimationClipPlayable.Create(gFk, outClip);
                            pFk.SetApplyFootIK(false);
                            pFk.SetApplyPlayableIK(false);
                            oFk.SetSourcePlayable(pFk);
                            gFk.Play();
                            for (int f = 0; f < numFrames; f++)
                            {
                                pFk.SetTime(f * dt);
                                gFk.Evaluate(0f);
                                fkLFPos[f] = lFoot.position;
                                fkRFPos[f] = rFoot.position;
                                fkLFRot[f] = lFoot.rotation;
                                fkRFRot[f] = rFoot.rotation;
                            }
                            fkLFPos[numFrames] = fkLFPos[0];
                            fkRFPos[numFrames] = fkRFPos[0];
                            fkLFRot[numFrames] = fkLFRot[0];
                            fkRFRot[numFrames] = fkRFRot[0];
                        }
                        finally { if (gFk.IsValid()) gFk.Destroy(); }

                        var goalLT = new Vector3[numFrames + 1];
                        var goalRT = new Vector3[numFrames + 1];
                        var goalLQ = new Quaternion[numFrames + 1];
                        var goalRQ = new Quaternion[numFrames + 1];
                        for (int f = 0; f <= numFrames; f++)
                        {
                            goalLT[f] = Vector3.zero;
                            goalRT[f] = Vector3.zero;
                            goalLQ[f] = Quaternion.identity;
                            goalRQ[f] = Quaternion.identity;
                        }
                        for (int ikIter = 0; ikIter < 8; ikIter++)
                        {
                            WriteArrayCurve("LeftFootT.x", f => goalLT[f].x);
                            WriteArrayCurve("LeftFootT.y", f => goalLT[f].y);
                            WriteArrayCurve("LeftFootT.z", f => goalLT[f].z);
                            WriteArrayCurve("LeftFootQ.x", f => goalLQ[f].x);
                            WriteArrayCurve("LeftFootQ.y", f => goalLQ[f].y);
                            WriteArrayCurve("LeftFootQ.z", f => goalLQ[f].z);
                            WriteArrayCurve("LeftFootQ.w", f => goalLQ[f].w);
                            WriteArrayCurve("RightFootT.x", f => goalRT[f].x);
                            WriteArrayCurve("RightFootT.y", f => goalRT[f].y);
                            WriteArrayCurve("RightFootT.z", f => goalRT[f].z);
                            WriteArrayCurve("RightFootQ.x", f => goalRQ[f].x);
                            WriteArrayCurve("RightFootQ.y", f => goalRQ[f].y);
                            WriteArrayCurve("RightFootQ.z", f => goalRQ[f].z);
                            WriteArrayCurve("RightFootQ.w", f => goalRQ[f].w);

                            var gIk = PlayableGraph.Create("SupineFootIK");
                            try
                            {
                                gIk.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                                var oIk = AnimationPlayableOutput.Create(gIk, "Anim", animator);
                                var pIk = AnimationClipPlayable.Create(gIk, outClip);
                                pIk.SetApplyFootIK(true);
                                pIk.SetApplyPlayableIK(false);
                                oIk.SetSourcePlayable(pIk);
                                gIk.Play();
                                for (int f = 0; f < numFrames; f++)
                                {
                                    pIk.SetTime(f * dt);
                                    gIk.Evaluate(0f);

                                    Quaternion bodyRot = combinedRootRot[f];
                                    Quaternion invB = Quaternion.Inverse(bodyRot);

                                    if (extendedLegs)
                                    {
                                        // Under Unity ApplyFootIK(true), placing the foot target slightly past full leg reach (+0.08m along +Z)
                                        // pulls the 2-bone FootIK fully straight (~178 deg, eliminating the +25mm anti-singularity upward knee pop!)
                                        // while aiming the straight leg ray right along y = 0 so ProxThigh, DistThigh, Calf, and Heel ALL rest on floor!
                                        if (ikIter == 0)
                                        {
                                            Vector3 desiredL = fkLFPos[f] + new Vector3(0f, -0.025f, 0.08f);
                                            Vector3 desiredR = fkRFPos[f] + new Vector3(0f, -0.025f, 0.08f);
                                            goalLT[f] += invB * (desiredL - lFoot.position) / hScale;
                                            goalRT[f] += invB * (desiredR - rFoot.position) / hScale;
                                        }
                                        else
                                        {
                                            // Keep X locked, keep Z stretched +0.08m beyond actual ankle so knee stays dead-straight,
                                            // and drive Y closed-loop so actual baked Thigh/Calf/Heel sit flush at y = 0.0mm!
                                            float errXL = fkLFPos[f].x - lFoot.position.x;
                                            float errXR = fkRFPos[f].x - rFoot.position.x;
                                            float errY = 0f;
                                            if (f == 0)
                                            {
                                                MeasureThighProxDistMinY(out float pTh, out float dTh, out float oTh);
                                                float cY = MeasureMinY(calfVerts);
                                                MeasureFootHeelToeMinY(lFootVerts, lFoot, out float hL, out _, out float sL);
                                                // Pull straight leg downward until DistThigh & Calf rest flush on y = 0.0mm (avoiding deep floor clip)
                                                float lowLeg = Mathf.Min(oTh, Mathf.Min(cY + 0.002f, sL + 0.002f));
                                                errY = Mathf.Clamp(-lowLeg * 0.90f, -0.04f, 0.04f);
                                            }
                                            // Broadcast frame-0 ground Y correction evenly to all frames so FootDrift stays minimal
                                            Vector3 deltaL = new Vector3(errXL, errY, 0f);
                                            Vector3 deltaR = new Vector3(errXR, errY, 0f);
                                            if (f == 0 && Math.Abs(errY) > 1e-5f)
                                            {
                                                for (int ff = 0; ff < numFrames; ff++)
                                                {
                                                    Quaternion invBf = Quaternion.Inverse(combinedRootRot[ff]);
                                                    goalLT[ff] += invBf * new Vector3(0f, errY, 0f) / hScale;
                                                    goalRT[ff] += invBf * new Vector3(0f, errY, 0f) / hScale;
                                                }
                                                deltaL.y = 0f; deltaR.y = 0f;
                                            }
                                            goalLT[f] += invB * deltaL / hScale;
                                            goalRT[f] += invB * deltaR / hScale;
                                        }
                                    }
                                    else
                                    {
                                        goalLT[f] += invB * (fkLFPos[f] - lFoot.position) / hScale;
                                        goalRT[f] += invB * (fkRFPos[f] - rFoot.position) / hScale;
                                    }

                                    Quaternion dWorldL = fkLFRot[f] * Quaternion.Inverse(lFoot.rotation);
                                    Quaternion dWorldR = fkRFRot[f] * Quaternion.Inverse(rFoot.rotation);
                                    goalLQ[f] = ((invB * dWorldL * bodyRot) * goalLQ[f]).normalized;
                                    goalRQ[f] = ((invB * dWorldR * bodyRot) * goalRQ[f]).normalized;
                                    if (f > 0 && Quaternion.Dot(goalLQ[f], goalLQ[f - 1]) < 0f)
                                        goalLQ[f] = new Quaternion(-goalLQ[f].x, -goalLQ[f].y, -goalLQ[f].z, -goalLQ[f].w);
                                    if (f > 0 && Quaternion.Dot(goalRQ[f], goalRQ[f - 1]) < 0f)
                                        goalRQ[f] = new Quaternion(-goalRQ[f].x, -goalRQ[f].y, -goalRQ[f].z, -goalRQ[f].w);
                                }
                                goalLT[numFrames] = goalLT[0];
                                goalRT[numFrames] = goalRT[0];
                                goalLQ[numFrames] = goalLQ[0];
                                goalRQ[numFrames] = goalRQ[0];
                            }
                            finally { if (gIk.IsValid()) gIk.Destroy(); }
                        }
                        // Final write after last iteration
                        WriteArrayCurve("LeftFootT.x", f => goalLT[f].x);
                        WriteArrayCurve("LeftFootT.y", f => goalLT[f].y);
                        WriteArrayCurve("LeftFootT.z", f => goalLT[f].z);
                        WriteArrayCurve("LeftFootQ.x", f => goalLQ[f].x);
                        WriteArrayCurve("LeftFootQ.y", f => goalLQ[f].y);
                        WriteArrayCurve("LeftFootQ.z", f => goalLQ[f].z);
                        WriteArrayCurve("LeftFootQ.w", f => goalLQ[f].w);
                        WriteArrayCurve("RightFootT.x", f => goalRT[f].x);
                        WriteArrayCurve("RightFootT.y", f => goalRT[f].y);
                        WriteArrayCurve("RightFootT.z", f => goalRT[f].z);
                        WriteArrayCurve("RightFootQ.x", f => goalRQ[f].x);
                        WriteArrayCurve("RightFootQ.y", f => goalRQ[f].y);
                        WriteArrayCurve("RightFootQ.z", f => goalRQ[f].z);
                        WriteArrayCurve("RightFootQ.w", f => goalRQ[f].w);

                        if (File.Exists(Path.GetFullPath(Path.Combine(Application.dataPath, "..", outPath))))
                            AssetDatabase.DeleteAsset(outPath);
                        AssetDatabase.CreateAsset(outClip, outPath);
                        AssetDatabase.SaveAssets();
                        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                        outClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);

                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SUPINE_BUILD_OK[{0}]: src={1} frames={2} fps={3:F1} dur={4:F3}s ElbowYBefore={5:F1}mm ElbowYAfter={6:F1}mm ArmSkinMinY={7:F1}mm ArmFbBoost={8:F3}",
                            outName, Path.GetFileName(srcPath), numFrames, fps, outClip.length,
                            minElbowYBefore * 1000f, minElbowYAfter * 1000f, minArmSkinY * 1000f, maxArmFbLift));
                    }
                    else
                    {
                        outClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);
                        if (outClip == null)
                            throw new FileNotFoundException($"Derived clip not found for -diagnoseOnly: {outPath}");
                    }

                    // 4. Full Closed-Loop Verification (FootIK=ON + SoftBody + SelfHandBreastRig + GPZ)
                    bool isAlt = outName.IndexOf("Alt", StringComparison.OrdinalIgnoreCase) >= 0;
                    float stateLiftGain = isAlt ? 2.20f : 1.60f;
                    float stateUnderLift = isAlt ? 0.018f : 0.011f;
                    float stateSqueeze = 0.70f;
                    float evalDt = 1f / 30f;
                    int evalFrames = Mathf.Max(30, Mathf.RoundToInt(outClip.length * 30f));

                    float maxBodyDriftMm = 0f, maxFootDriftMm = 0f, minTorsoY = float.MaxValue, minSoleY = float.MaxValue;
                    float minHeadY = float.MaxValue, minArmY = float.MaxValue, maxHandDispMm = 0f, maxBreastDispMm = 0f;
                    Vector3 refHips = Vector3.zero, refChest = Vector3.zero, refLF = Vector3.zero, refRF = Vector3.zero;
                    Vector3 refLHand = Vector3.zero, refRHand = Vector3.zero, refBL = Vector3.zero, refBR = Vector3.zero;
                    float minSoleL = float.MaxValue, minSoleR = float.MaxValue;
                    float footFlatTiltDeg = 0f;

                    float minHeelL = float.MaxValue, minToeL = float.MaxValue, minHeelR = float.MaxValue, minToeR = float.MaxValue;
                    float minProxThighY = float.MaxValue, minDistThighY = float.MaxValue, minCalfY = float.MaxValue;
                    float minFaceY = float.MaxValue, minHairSkullY = float.MaxValue, minHairAllY = float.MaxValue;
                    string worstHairName = "none";
                    var floorGuardHandle = SupineSpringBoneFloorGuard.Attach(charGo, headT != null ? headT.position : Vector3.zero, floorSurfaceY: 0.024f);
                    foreach (var sp in springs) sp.Setup(force: true);
                    float diagKneeDeg = 0f;
                    var gVer = PlayableGraph.Create("VerifySupine");
                    try
                    {
                        gVer.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var oVer = AnimationPlayableOutput.Create(gVer, "Anim", animator);
                        var pVer = AnimationClipPlayable.Create(gVer, outClip);
                        // Extended-leg supine clips play bit-exact FK (FootIK=false prevents Unity's forced 172.5 deg +22mm knee pop!)
                        pVer.SetApplyFootIK(!extendedLegs);
                        pVer.SetApplyPlayableIK(false);
                        oVer.SetSourcePlayable(pVer);
                        gVer.Play();

                        if (sb != null) sb.ResetSimulationState();
                        if (rig != null)
                        {
                            rig.SetContactModeOverride(false, HandContactMode.BreastSurfaceSocketIK);
                            rig.ResetWeightsImmediate(1.0f, 1.0f, stateSqueeze, stateLiftGain, 1.0f, stateUnderLift);
                            rig.SetInteractionTargets(1.0f, 1.0f, stateSqueeze, stateLiftGain, 10f, 1.0f, stateUnderLift, CleavageSocketMode.Normal);
                            rig.ClearJointAngleOverrides();
                        }

                        // Warm-up 24 frames
                        for (int w = 0; w < 24; w++)
                        {
                            pVer.SetTime((w * evalDt) % Mathf.Max(0.1f, outClip.length));
                            gVer.Evaluate(0f);
                            if (rig != null) rig.StepHandFit(evalDt);
                            foreach (var sp in springs) sp.ManualUpdate(evalDt);
                            if (sb != null) sb.StepSoftBody(evalDt);
                        }

                        for (int f = 0; f < evalFrames; f++)
                        {
                            pVer.SetTime(((24 + f) * evalDt) % Mathf.Max(0.1f, outClip.length));
                            gVer.Evaluate(0f);
                            if (rig != null) rig.StepHandFit(evalDt);
                            foreach (var sp in springs) sp.ManualUpdate(evalDt);
                            if (sb != null) sb.StepSoftBody(evalDt);

                            if (f == 0)
                            {
                                refHips = hipsT.position;
                                refChest = chestT.position;
                                refLF = lFoot.position;
                                refRF = rFoot.position;
                                refLHand = animator.GetBoneTransform(HumanBodyBones.LeftHand).position;
                                refRHand = animator.GetBoneTransform(HumanBodyBones.RightHand).position;
                                if (sb != null && sb.breastLeft != null) refBL = sb.breastLeft.position;
                                if (sb != null && sb.breastRight != null) refBR = sb.breastRight.position;
                                if (lToes != null)
                                {
                                    Vector3 ft = lToes.position - lFoot.position;
                                    footFlatTiltDeg = Mathf.Abs(Mathf.Atan2(ft.y, Mathf.Max(1e-4f, new Vector2(ft.x, ft.z).magnitude)) * Mathf.Rad2Deg);
                                }
                            }
                            else
                            {
                                float dBody = Mathf.Max(Vector3.Distance(hipsT.position, refHips), Vector3.Distance(chestT.position, refChest)) * 1000f;
                                float dFoot = Mathf.Max(Vector3.Distance(lFoot.position, refLF), Vector3.Distance(rFoot.position, refRF)) * 1000f;
                                if (dBody > maxBodyDriftMm) maxBodyDriftMm = dBody;
                                if (dFoot > maxFootDriftMm) maxFootDriftMm = dFoot;

                                float dHand = Mathf.Max(
                                    Vector3.Distance(animator.GetBoneTransform(HumanBodyBones.LeftHand).position, refLHand),
                                    Vector3.Distance(animator.GetBoneTransform(HumanBodyBones.RightHand).position, refRHand)) * 1000f;
                                if (dHand > maxHandDispMm) maxHandDispMm = dHand;

                                if (sb != null && sb.breastLeft != null && sb.breastRight != null)
                                {
                                    float dB = Mathf.Max(Vector3.Distance(sb.breastLeft.position, refBL), Vector3.Distance(sb.breastRight.position, refBR)) * 1000f;
                                    if (dB > maxBreastDispMm) maxBreastDispMm = dB;
                                }
                            }

                            if (f % 4 == 0)
                            {
                                if (f == 0)
                                    diagKneeDeg = MeasureSignedKneeDeg(lUpperLeg, lLowerLeg, lFoot);
                                minTorsoY = Mathf.Min(minTorsoY, MeasureMinY(torsoVerts));
                                MeasureThighProxDistMinY(out float pTh, out float dTh, out _);
                                minProxThighY = Mathf.Min(minProxThighY, pTh);
                                minDistThighY = Mathf.Min(minDistThighY, dTh);
                                minCalfY = Mathf.Min(minCalfY, MeasureMinY(calfVerts));
                                MeasureFootHeelToeMinY(lFootVerts, lFoot, out float hL, out float tL, out float sL);
                                MeasureFootHeelToeMinY(rFootVerts, rFoot, out float hR, out float tR, out float sR);
                                minHeelL = Mathf.Min(minHeelL, hL); minToeL = Mathf.Min(minToeL, tL);
                                minHeelR = Mathf.Min(minHeelR, hR); minToeR = Mathf.Min(minToeR, tR);
                                minSoleL = Mathf.Min(minSoleL, sL);
                                minSoleR = Mathf.Min(minSoleR, sR);
                                minSoleY = Mathf.Min(minSoleY, Mathf.Min(sL, sR));
                                MeasureHeadAndHairMinY(out float fY, out float hsY, out float haY);
                                minFaceY = Mathf.Min(minFaceY, fY);
                                minHairSkullY = Mathf.Min(minHairSkullY, hsY);
                                if (haY < minHairAllY)
                                {
                                    minHairAllY = haY;
                                    MeasureWorstHairSmr(out worstHairName, out _);
                                }
                                minHeadY = Mathf.Min(minHeadY, Mathf.Min(fY, hsY));
                                minArmY = Mathf.Min(minArmY, MeasureMinY(armVerts));
                            }
                        }
                    }
                    finally
                    {
                        if (gVer.IsValid()) gVer.Destroy();
                        SupineSpringBoneFloorGuard.Detach(floorGuardHandle);
                    }

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SUPINE_DIAG[{0}]: BodyDrift={1:F3}mm FootDrift={2:F3}mm TorsoMinY={3:F1}mm Thigh(Prox={4:F1},Dist={5:F1})mm CalfMinY={6:F1}mm HeelMinY=({7:F1},{8:F1})mm KneeIK={16:F1}deg FaceMinY={9:F1}mm HairBaseMinY={10:F1}mm HairAllMinY={11:F1}mm({12}) ArmSkinMinY={13:F1}mm HandStroke={14:F1}mm BreastDisp={15:F1}mm",
                        outName, maxBodyDriftMm, maxFootDriftMm, minTorsoY * 1000f,
                        minProxThighY * 1000f, minDistThighY * 1000f, minCalfY * 1000f,
                        minHeelL * 1000f, minHeelR * 1000f,
                        minFaceY * 1000f, minHairSkullY * 1000f, minHairAllY * 1000f, worstHairName,
                        minArmY * 1000f, maxHandDispMm, maxBreastDispMm, diagKneeDeg));

                    resultClips.Add(string.Format(CultureInfo.InvariantCulture,
                        "{{\"clip\":\"{0}\",\"duration_sec\":{1:F3},\"body_drift_mm\":{2:F3},\"foot_drift_mm\":{3:F3},\"torso_min_y_mm\":{4:F1},\"heel_min_y_mm\":{5:F1},\"toe_min_y_mm\":{6:F1},\"face_min_y_mm\":{7:F1},\"hair_base_min_y_mm\":{8:F1},\"hair_all_min_y_mm\":{9:F1},\"arm_min_y_mm\":{10:F1},\"hand_stroke_mm\":{11:F1},\"breast_disp_mm\":{12:F1}",
                        outPath, outClip.length, maxBodyDriftMm, maxFootDriftMm, minTorsoY * 1000f,
                        Mathf.Min(minHeelL, minHeelR) * 1000f, Mathf.Min(minToeL, minToeR) * 1000f,
                        minFaceY * 1000f, minHairSkullY * 1000f, minHairAllY * 1000f, minArmY * 1000f, maxHandDispMm, maxBreastDispMm) + "}");
                }

                Debug.Log("RESULT_JSON:{\"status\":\"ok\",\"variant\":\"" + charGo.name + "\",\"clips\":[" + string.Join(",", resultClips) + "]}");
                }
                finally
                {
                    handler?.Dispose();
                    if (bakeMesh != null) UnityEngine.Object.DestroyImmediate(bakeMesh);
                    for (int si = 0; si < allSmrs.Length; si++)
                    {
                        if (allSmrs[si] != null)
                        {
                            allSmrs[si].forceMatrixRecalculationPerRender = savedSmrForce[si];
                            allSmrs[si].updateWhenOffscreen = savedSmrOff[si];
                            allSmrs[si].quality = savedSmrQuality[si];
                        }
                    }
                    if (bodySmr != null)
                    {
                        bodySmr.forceMatrixRecalculationPerRender = savedForce;
                        bodySmr.updateWhenOffscreen = savedOff;
                        bodySmr.quality = savedBodyQuality;
                    }
                    for (int si = 0; si < springs.Length; si++)
                        if (springs[si] != null) springs[si].m_updateType = savedSpringTypes[si];
                    animator.enabled = prevAnimEnabled;
                    animator.applyRootMotion = prevAnimRootMotion;
                    animator.cullingMode = prevAnimCulling;
                }

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("SUPINE_DERIVE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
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
