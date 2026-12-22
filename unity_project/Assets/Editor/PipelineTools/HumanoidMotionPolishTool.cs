using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
    /// Reusable, parameterized Unity Editor tool for diagnosing and polishing Humanoid loop motions:
    ///   - Zero-phase periodic Gaussian denoising (eliminates high-frequency tremor with exact loop closure)
    ///   - Torso / lumbar arch adjustment (Hips pitch + Spine/Chest Front-Back & lateral centering)
    ///   - Analytical 2-bone Arm IK to keep hands naturally planted on the floor when upper torso rises
    ///   - World-space Neck + Head look-forward solver (with optional subtle natural oscillation retention)
    ///   - Comprehensive quantitative diagnostics (-diagnoseOnly true) for jitter, lumbar arch, head gaze,
    ///     grounding, arm reach, and loop seam BEFORE recording any preview video.
    /// </summary>
    public static class HumanoidMotionPolishTool
    {
        private const string DefaultScenePath = "Assets/Scenes/MilltinaMotionTest.unity";

        // Unity Humanoid standard muscle names (indexed by HumanTrait.MuscleName)
        private static int FindMuscle(string name)
        {
            string[] names = HumanTrait.MuscleName;
            for (int i = 0; i < names.Length; i++)
            {
                if (string.Equals(names[i], name, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        public static void PolishHumanoidClipBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string sourceClipPath = GetArg(args, "-sourceClip", "");
                if (string.IsNullOrWhiteSpace(sourceClipPath))
                    throw new ArgumentException("Missing required argument: -sourceClip <Assets/...anim>");

                string outputFolder = GetArg(args, "-outputFolder", Path.GetDirectoryName(sourceClipPath)?.Replace("\\", "/") ?? "Assets/GameCharacters/Common/Motions/Kimodo_Grind");
                string clipName = GetArg(args, "-clipName", Path.GetFileNameWithoutExtension(sourceClipPath) + "_polished");
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);

                // Smoothing
                float smoothSigmaFrames = float.Parse(GetArg(args, "-smoothSigmaFrames", "3.5"), CultureInfo.InvariantCulture);
                int smoothPasses = int.Parse(GetArg(args, "-smoothPasses", "2"), CultureInfo.InvariantCulture);

                // Torso / Lumbar arch refinement
                float hipsPitchDeltaDeg = float.Parse(GetArg(args, "-hipsPitchDeltaDeg", "0.0"), CultureInfo.InvariantCulture);
                bool preserveLegsOnHipsPitch = !string.Equals(GetArg(args, "-preserveLegsOnHipsPitch", "true"), "false", StringComparison.OrdinalIgnoreCase);
                float spineFrontBackBias = float.Parse(GetArg(args, "-spineFrontBackBias", "0.0"), CultureInfo.InvariantCulture);
                float spineFrontBackScale = float.Parse(GetArg(args, "-spineFrontBackScale", "1.0"), CultureInfo.InvariantCulture);
                float chestFrontBackBias = float.Parse(GetArg(args, "-chestFrontBackBias", "0.0"), CultureInfo.InvariantCulture);
                float chestFrontBackScale = float.Parse(GetArg(args, "-chestFrontBackScale", "1.0"), CultureInfo.InvariantCulture);
                float centerTorsoLateral = float.Parse(GetArg(args, "-centerTorsoLateral", "0.0"), CultureInfo.InvariantCulture);
                float hipsYOffsetMeters = float.Parse(GetArg(args, "-hipsYOffsetMeters", "0.0"), CultureInfo.InvariantCulture);
                float hipsZScale = float.Parse(GetArg(args, "-hipsZScale", "1.0"), CultureInfo.InvariantCulture);
                float hipsZMinShiftMeters = float.Parse(GetArg(args, "-hipsZMinShiftMeters", "0.0"), CultureInfo.InvariantCulture);
                float hipsZMaxShiftMeters = float.Parse(GetArg(args, "-hipsZMaxShiftMeters", "0.0"), CultureInfo.InvariantCulture);

                // Periodic orbit / lateral sway / rhythm derivation (default 0 = disabled, bit-identical)
                float hipsLateralAmpMeters = float.Parse(GetArg(args, "-hipsLateralAmpMeters", "0.0"), CultureInfo.InvariantCulture);
                float orbitCycles = float.Parse(GetArg(args, "-orbitCycles", "3.0"), CultureInfo.InvariantCulture);
                float orbitPhaseDeg = float.Parse(GetArg(args, "-orbitPhaseDeg", "0.0"), CultureInfo.InvariantCulture);
                float hipsRollAmpDeg = float.Parse(GetArg(args, "-hipsRollAmpDeg", "0.0"), CultureInfo.InvariantCulture);
                float hipsYawAmpDeg = float.Parse(GetArg(args, "-hipsYawAmpDeg", "0.0"), CultureInfo.InvariantCulture);
                float torsoLateralSwayAmp = float.Parse(GetArg(args, "-torsoLateralSwayAmp", "0.0"), CultureInfo.InvariantCulture);
                float torsoTwistAmp = float.Parse(GetArg(args, "-torsoTwistAmp", "0.0"), CultureInfo.InvariantCulture);
                float hipsVerticalWaveAmpMeters = float.Parse(GetArg(args, "-hipsVerticalWaveAmpMeters", "0.0"), CultureInfo.InvariantCulture);
                float freezeBaseAtTimeSec = float.Parse(GetArg(args, "-freezeBaseAtTimeSec", "-1.0"), CultureInfo.InvariantCulture);
                float spineAxisTwistDeg = float.Parse(GetArg(args, "-spineAxisTwistDeg", "0.0"), CultureInfo.InvariantCulture);
                float spineTwistShare = float.Parse(GetArg(args, "-spineTwistShare", "0.38"), CultureInfo.InvariantCulture);
                float shoulderCounterRollRatio = float.Parse(GetArg(args, "-shoulderCounterRollRatio", "0.22"), CultureInfo.InvariantCulture);
                float headRollFollowRatio = float.Parse(GetArg(args, "-headRollFollowRatio", "0.15"), CultureInfo.InvariantCulture);
                float cleavagePivotRadiusMeters = float.Parse(GetArg(args, "-cleavagePivotRadiusMeters", "0.0"), CultureInfo.InvariantCulture);
                float cleavagePivotDropGain = float.Parse(GetArg(args, "-cleavagePivotDropGain", "0.0"), CultureInfo.InvariantCulture);
                bool autoClavicleReachAssist = string.Equals(GetArg(args, "-autoClavicleReachAssist", "false"), "true", StringComparison.OrdinalIgnoreCase);

                // Arm IK grounding when torso rises
                bool enableArmIK = !string.Equals(GetArg(args, "-enableArmIK", "true"), "false", StringComparison.OrdinalIgnoreCase);
                float armIKMaxReachRatio = float.Parse(GetArg(args, "-armIKMaxReachRatio", "0.95"), CultureInfo.InvariantCulture);
                float handTargetZShift = float.Parse(GetArg(args, "-handTargetZShift", "0.0"), CultureInfo.InvariantCulture);
                float handTargetXScale = float.Parse(GetArg(args, "-handTargetXScale", "1.0"), CultureInfo.InvariantCulture);
                float handTargetYFloor = float.Parse(GetArg(args, "-handTargetYFloor", "-1.0"), CultureInfo.InvariantCulture);
                float handLockStrength = float.Parse(GetArg(args, "-handLockStrength", "0.0"), CultureInfo.InvariantCulture);

                // Look-forward Neck/Head solver
                bool enableLookForward = !string.Equals(GetArg(args, "-enableLookForward", "true"), "false", StringComparison.OrdinalIgnoreCase);
                float headTargetPitchDeg = float.Parse(GetArg(args, "-headTargetPitchDeg", "2.0"), CultureInfo.InvariantCulture);
                float headTargetYawDeg = float.Parse(GetArg(args, "-headTargetYawDeg", "0.0"), CultureInfo.InvariantCulture);
                float headNeckShare = float.Parse(GetArg(args, "-headNeckShare", "0.42"), CultureInfo.InvariantCulture);
                float headKeepMotionRatio = float.Parse(GetArg(args, "-headKeepMotionRatio", "0.15"), CultureInfo.InvariantCulture);
                bool lockHeadWorldPosition = string.Equals(GetArg(args, "-lockHeadWorldPosition", "false"), "true", StringComparison.OrdinalIgnoreCase);
                bool lockHandsToHead = string.Equals(GetArg(args, "-lockHandsToHead", "false"), "true", StringComparison.OrdinalIgnoreCase);

                // Grounding & kneeling lower-body refinement
                bool groundLowestContact = string.Equals(GetArg(args, "-groundLowestContact", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float targetMinContactY = float.Parse(GetArg(args, "-targetMinContactY", "0.025"), CultureInfo.InvariantCulture);
                float kneelFootTargetY = float.Parse(GetArg(args, "-kneelFootTargetY", "-1.0"), CultureInfo.InvariantCulture);
                bool syncFootIK = !string.Equals(GetArg(args, "-syncFootIK", "true"), "false", StringComparison.OrdinalIgnoreCase);
                bool enableKneelLegIK = string.Equals(GetArg(args, "-enableKneelLegIK", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float kneelKneeBackOffset = float.Parse(GetArg(args, "-kneelKneeBackOffset", "0.12"), CultureInfo.InvariantCulture);
                float kneelKneeY = float.Parse(GetArg(args, "-kneelKneeY", "0.036"), CultureInfo.InvariantCulture);
                float kneelKneeHalfWidth = float.Parse(GetArg(args, "-kneelKneeHalfWidth", "0.078"), CultureInfo.InvariantCulture);
                bool lockConstantHeight = string.Equals(GetArg(args, "-lockConstantHeight", "false"), "true", StringComparison.OrdinalIgnoreCase);

                PolishHumanoidClip(
                    sourceClipPath, outputFolder, clipName, scenePath, variantIndex, diagnoseOnly,
                    smoothSigmaFrames, smoothPasses,
                    hipsPitchDeltaDeg, preserveLegsOnHipsPitch, spineFrontBackBias, spineFrontBackScale,
                    chestFrontBackBias, chestFrontBackScale, centerTorsoLateral, hipsYOffsetMeters,
                    enableArmIK, armIKMaxReachRatio, handTargetZShift, handTargetYFloor, handLockStrength,
                    enableLookForward, headTargetPitchDeg, headTargetYawDeg, headNeckShare, headKeepMotionRatio,
                    groundLowestContact, targetMinContactY, kneelFootTargetY, syncFootIK,
                    enableKneelLegIK, kneelKneeBackOffset, kneelKneeY, kneelKneeHalfWidth, hipsZScale, lockConstantHeight,
                    hipsZMinShiftMeters, hipsZMaxShiftMeters,
                    hipsLateralAmpMeters, orbitCycles, orbitPhaseDeg, hipsRollAmpDeg, hipsYawAmpDeg,
                    torsoLateralSwayAmp, torsoTwistAmp, hipsVerticalWaveAmpMeters,
                    freezeBaseAtTimeSec, spineAxisTwistDeg, spineTwistShare, shoulderCounterRollRatio, headRollFollowRatio,
                    handTargetXScale, cleavagePivotRadiusMeters, cleavagePivotDropGain, autoClavicleReachAssist,
                    lockHeadWorldPosition, lockHandsToHead);

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("POLISH_CLIP_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private struct FrameSample
        {
            public HumanPose Pose;
            public Vector3 HipsPos;
            public Quaternion HipsRot;
            public Vector3 SpinePos;
            public Vector3 ChestPos;
            public Vector3 HeadPos;
            public Vector3 LHandPos;
            public Quaternion LHandRot;
            public Vector3 RHandPos;
            public Quaternion RHandRot;
            public Vector3 LElbowPos;
            public Vector3 RElbowPos;
            public Vector3 LShoulderPos;
            public Vector3 RShoulderPos;
            public Vector3 LKneePos;
            public Vector3 RKneePos;
            public Vector3 LFootPos;
            public Vector3 RFootPos;
        }

        public static void PolishHumanoidClip(
            string sourceClipPath,
            string outputFolder,
            string clipName,
            string scenePath,
            int variantIndex,
            bool diagnoseOnly,
            float smoothSigmaFrames,
            int smoothPasses,
            float hipsPitchDeltaDeg,
            bool preserveLegsOnHipsPitch,
            float spineFrontBackBias,
            float spineFrontBackScale,
            float chestFrontBackBias,
            float chestFrontBackScale,
            float centerTorsoLateral,
            float hipsYOffsetMeters,
            bool enableArmIK,
            float armIKMaxReachRatio,
            float handTargetZShift,
            float handTargetYFloor,
            float handLockStrength,
            bool enableLookForward,
            float headTargetPitchDeg,
            float headTargetYawDeg,
            float headNeckShare,
            float headKeepMotionRatio,
            bool groundLowestContact,
            float targetMinContactY,
            float kneelFootTargetY = -1.0f,
            bool syncFootIK = true,
            bool enableKneelLegIK = false,
            float kneelKneeBackOffset = 0.12f,
            float kneelKneeY = 0.036f,
            float kneelKneeHalfWidth = 0.078f,
            float hipsZScale = 1.0f,
            bool lockConstantHeight = false,
            float hipsZMinShiftMeters = 0.0f,
            float hipsZMaxShiftMeters = 0.0f,
            float hipsLateralAmpMeters = 0.0f,
            float orbitCycles = 3.0f,
            float orbitPhaseDeg = 0.0f,
            float hipsRollAmpDeg = 0.0f,
            float hipsYawAmpDeg = 0.0f,
            float torsoLateralSwayAmp = 0.0f,
            float torsoTwistAmp = 0.0f,
            float hipsVerticalWaveAmpMeters = 0.0f,
            float freezeBaseAtTimeSec = -1.0f,
            float spineAxisTwistDeg = 0.0f,
            float spineTwistShare = 0.38f,
            float shoulderCounterRollRatio = 0.22f,
            float headRollFollowRatio = 0.15f,
            float handTargetXScale = 1.0f,
            float cleavagePivotRadiusMeters = 0.0f,
            float cleavagePivotDropGain = 0.0f,
            bool autoClavicleReachAssist = false,
            bool lockHeadWorldPosition = false,
            bool lockHandsToHead = false)
        {
            var srcClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(sourceClipPath);
            if (srcClip == null)
                throw new FileNotFoundException($"Source AnimationClip not found: {sourceClipPath}");
            if (!srcClip.isHumanMotion)
                throw new InvalidOperationException($"Clip is not a Humanoid clip: {sourceClipPath}");

            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
                throw new InvalidOperationException($"Failed to open scene: {scenePath}");

            var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
            GameObject charGo = null;
            if (harness != null)
            {
                harness.PrepareDeterministicDemo();
                int safeIdx = Mathf.Clamp(variantIndex, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
                harness.SelectVariant(safeIdx);
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                if (harness.variantInstances != null && harness.variantInstances.Length > safeIdx)
                    charGo = harness.variantInstances[safeIdx];
            }

            var animator = charGo != null
                ? charGo.GetComponentInChildren<Animator>(true)
                : UnityEngine.Object.FindFirstObjectByType<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
                throw new InvalidOperationException("Target character lacks a valid Humanoid Avatar.");
            if (charGo == null) charGo = animator.gameObject;

            var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
            if (ctrl != null)
            {
                ctrl.EnsurePreset();
                ctrl.ApplyBodyShape();
                ctrl.SyncSpringBoneFromPreset();
            }

            // Material/texture gate
            var smrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            int totalMats = 0, matsWithTex = 0, errShaders = 0;
            var seenMats = new HashSet<Material>();
            foreach (var s in smrs)
            {
                foreach (var m in s.sharedMaterials)
                {
                    if (m == null || !seenMats.Add(m)) continue;
                    totalMats++;
                    if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errShaders++;
                    if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                        (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                        matsWithTex++;
                }
            }
            if (errShaders > 0 || matsWithTex < totalMats)
                throw new InvalidOperationException($"Material/Texture gate failed: {matsWithTex}/{totalMats}, ErrShaders={errShaders}");

            // Always diagnose source clip first
            RunDetailedDiagnostics(charGo, animator, srcClip, "SOURCE", matsWithTex, totalMats, errShaders);
            if (diagnoseOnly)
                return;

            // --- POLISH PIPELINE ---
            float fps = srcClip.frameRate > 1f ? srcClip.frameRate : 30f;
            int numFrames = Mathf.Max(4, Mathf.RoundToInt(srcClip.length * fps));
            int muscleCount = HumanTrait.MuscleCount;

            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            Transform neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            Transform lShoulder = animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
            Transform rShoulder = animator.GetBoneTransform(HumanBodyBones.RightShoulder);
            Transform lUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform lLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform rLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            Transform lUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform rUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            Transform lKnee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform rKnee = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            Transform lFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            Transform lToes = animator.GetBoneTransform(HumanBodyBones.LeftToes);
            Transform rToes = animator.GetBoneTransform(HumanBodyBones.RightToes);

            bool prevEnabled = animator.enabled;
            bool prevRootMotion = animator.applyRootMotion;
            AnimatorCullingMode prevCulling = animator.cullingMode;
            HumanPoseHandler handler = null;
            AnimationClip savedClip = null;

            try
            {
            animator.enabled = true;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            handler = new HumanPoseHandler(animator.avatar, animator.transform);
            var samples = new FrameSample[numFrames];

            // Capture bind/rest Head forward & up in bone-local coordinates using T-pose (all muscles = 0)
            HumanPose tpose = new HumanPose { bodyPosition = new Vector3(0, 1, 0), bodyRotation = Quaternion.identity, muscles = new float[muscleCount] };
            handler.SetHumanPose(ref tpose);
            Vector3 headLocalFwd = head != null ? head.InverseTransformDirection(animator.transform.forward).normalized : Vector3.forward;
            Vector3 headLocalUp = head != null ? head.InverseTransformDirection(animator.transform.up).normalized : Vector3.up;
            Vector3 chestLocalRight = chest != null ? chest.InverseTransformDirection(animator.transform.right).normalized : Vector3.right;
            Quaternion headRestLocalToWorld = Quaternion.LookRotation(headLocalFwd, headLocalUp);
            Quaternion headLocalToCanon = Quaternion.Inverse(headRestLocalToWorld);

            // Capture T-pose arm & leg bone lengths + canonical local rest bases
            float lArmLen1 = (lUpperArm != null && lLowerArm != null) ? Vector3.Distance(lUpperArm.position, lLowerArm.position) : 0.25f;
            float lArmLen2 = (lLowerArm != null && lHand != null) ? Vector3.Distance(lLowerArm.position, lHand.position) : 0.23f;
            float rArmLen1 = (rUpperArm != null && rLowerArm != null) ? Vector3.Distance(rUpperArm.position, rLowerArm.position) : 0.25f;
            float rArmLen2 = (rLowerArm != null && rHand != null) ? Vector3.Distance(rLowerArm.position, rHand.position) : 0.23f;

            float lThighLen = (lUpperLeg != null && lKnee != null) ? Vector3.Distance(lUpperLeg.position, lKnee.position) : 0.258f;
            float rThighLen = (rUpperLeg != null && rKnee != null) ? Vector3.Distance(rUpperLeg.position, rKnee.position) : 0.258f;
            float lShinLen = (lKnee != null && lFoot != null) ? Vector3.Distance(lKnee.position, lFoot.position) : 0.273f;
            float rShinLen = (rKnee != null && rFoot != null) ? Vector3.Distance(rKnee.position, rFoot.position) : 0.273f;

            Quaternion invRestLUpperLeg = CaptureRestBoneBasis(lUpperLeg, lKnee, animator.transform.right);
            Quaternion invRestRUpperLeg = CaptureRestBoneBasis(rUpperLeg, rKnee, animator.transform.right);
            Quaternion invRestLLowerLeg = CaptureRestBoneBasis(lKnee, lFoot, animator.transform.right);
            Quaternion invRestRLowerLeg = CaptureRestBoneBasis(rKnee, rFoot, animator.transform.right);
            Quaternion invRestLFoot = CaptureRestFootBasis(lFoot, lToes, animator.transform.right);
            Quaternion invRestRFoot = CaptureRestFootBasis(rFoot, rToes, animator.transform.right);

            // Step 1: Sample all N frames of source clip
            PlayableGraph graph = PlayableGraph.Create("PolishSampleGraph");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var playable = AnimationClipPlayable.Create(graph, srcClip);
                var output = AnimationPlayableOutput.Create(graph, "Anim", animator);
                output.SetSourcePlayable(playable);
                graph.Play();

                for (int f = 0; f < numFrames; f++)
                {
                    float t = (float)f / fps;
                    playable.SetTime(t);
                    graph.Evaluate(0f);

                    var hp = new HumanPose();
                    handler.GetHumanPose(ref hp);
                    var fs = new FrameSample
                    {
                        Pose = new HumanPose
                        {
                            bodyPosition = hp.bodyPosition,
                            bodyRotation = hp.bodyRotation,
                            muscles = (float[])hp.muscles.Clone()
                        },
                        HipsPos = hips != null ? hips.position : Vector3.zero,
                        HipsRot = hips != null ? hips.rotation : Quaternion.identity,
                        SpinePos = spine != null ? spine.position : Vector3.zero,
                        ChestPos = chest != null ? chest.position : Vector3.zero,
                        HeadPos = head != null ? head.position : Vector3.zero,
                        LHandPos = lHand != null ? lHand.position : Vector3.zero,
                        LHandRot = lHand != null ? lHand.rotation : Quaternion.identity,
                        RHandPos = rHand != null ? rHand.position : Vector3.zero,
                        RHandRot = rHand != null ? rHand.rotation : Quaternion.identity,
                        LElbowPos = lLowerArm != null ? lLowerArm.position : Vector3.zero,
                        RElbowPos = rLowerArm != null ? rLowerArm.position : Vector3.zero,
                        LShoulderPos = lUpperArm != null ? lUpperArm.position : Vector3.zero,
                        RShoulderPos = rUpperArm != null ? rUpperArm.position : Vector3.zero,
                        LKneePos = lKnee != null ? lKnee.position : Vector3.zero,
                        RKneePos = rKnee != null ? rKnee.position : Vector3.zero,
                        LFootPos = lFoot != null ? lFoot.position : Vector3.zero,
                        RFootPos = rFoot != null ? rFoot.position : Vector3.zero,
                    };
                    samples[f] = fs;
                }
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
            }

            // Step 2: Zero-phase periodic Gaussian smoothing on bodyPosition, bodyRotation, muscles[], and world hand targets
            var bodyPos = new Vector3[numFrames];
            var bodyRot = new Quaternion[numFrames];
            var muscles = new float[muscleCount][];
            for (int m = 0; m < muscleCount; m++) muscles[m] = new float[numFrames];
            var lHandPosArr = new Vector3[numFrames];
            var rHandPosArr = new Vector3[numFrames];
            var lHandRotArr = new Quaternion[numFrames];
            var rHandRotArr = new Quaternion[numFrames];
            var lElbowPoleArr = new Vector3[numFrames];
            var rElbowPoleArr = new Vector3[numFrames];

            for (int f = 0; f < numFrames; f++)
            {
                bodyPos[f] = samples[f].Pose.bodyPosition;
                bodyRot[f] = samples[f].Pose.bodyRotation;
                if (f > 0 && Quaternion.Dot(bodyRot[f], bodyRot[0]) < 0f)
                    bodyRot[f] = Negate(bodyRot[f]);
                for (int m = 0; m < muscleCount; m++)
                    muscles[m][f] = samples[f].Pose.muscles[m];

                lHandPosArr[f] = samples[f].LHandPos;
                rHandPosArr[f] = samples[f].RHandPos;
                lHandRotArr[f] = samples[f].LHandRot;
                rHandRotArr[f] = samples[f].RHandRot;
                if (f > 0 && Quaternion.Dot(lHandRotArr[f], lHandRotArr[0]) < 0f) lHandRotArr[f] = Negate(lHandRotArr[f]);
                if (f > 0 && Quaternion.Dot(rHandRotArr[f], rHandRotArr[0]) < 0f) rHandRotArr[f] = Negate(rHandRotArr[f]);
                lElbowPoleArr[f] = samples[f].LElbowPos - 0.5f * (samples[f].LShoulderPos + samples[f].LHandPos);
                rElbowPoleArr[f] = samples[f].RElbowPos - 0.5f * (samples[f].RShoulderPos + samples[f].RHandPos);
            }

            if (smoothSigmaFrames > 0.05f && smoothPasses > 0)
            {
                for (int pass = 0; pass < smoothPasses; pass++)
                {
                    bodyPos = SmoothPeriodicVec3(bodyPos, smoothSigmaFrames);
                    bodyRot = SmoothPeriodicQuat(bodyRot, smoothSigmaFrames);
                    for (int m = 0; m < muscleCount; m++)
                        muscles[m] = SmoothPeriodicFloat(muscles[m], smoothSigmaFrames);
                    lHandPosArr = SmoothPeriodicVec3(lHandPosArr, smoothSigmaFrames);
                    rHandPosArr = SmoothPeriodicVec3(rHandPosArr, smoothSigmaFrames);
                    lHandRotArr = SmoothPeriodicQuat(lHandRotArr, smoothSigmaFrames);
                    rHandRotArr = SmoothPeriodicQuat(rHandRotArr, smoothSigmaFrames);
                    lElbowPoleArr = SmoothPeriodicVec3(lElbowPoleArr, smoothSigmaFrames);
                    rElbowPoleArr = SmoothPeriodicVec3(rElbowPoleArr, smoothSigmaFrames);
                }
            }

            if (freezeBaseAtTimeSec >= 0f)
            {
                int freezeIdx = Mathf.Clamp(Mathf.RoundToInt(freezeBaseAtTimeSec * fps), 0, numFrames - 1);
                Vector3 fPos = bodyPos[freezeIdx];
                Quaternion fRot = bodyRot[freezeIdx];
                Vector3 fLHandP = lHandPosArr[freezeIdx];
                Vector3 fRHandP = rHandPosArr[freezeIdx];
                Quaternion fLHandR = lHandRotArr[freezeIdx];
                Quaternion fRHandR = rHandRotArr[freezeIdx];
                Vector3 fLElbow = lElbowPoleArr[freezeIdx];
                Vector3 fRElbow = rElbowPoleArr[freezeIdx];
                var fMuscles = new float[muscleCount];
                for (int m = 0; m < muscleCount; m++) fMuscles[m] = muscles[m][freezeIdx];

                for (int f = 0; f < numFrames; f++)
                {
                    bodyPos[f] = fPos;
                    bodyRot[f] = fRot;
                    lHandPosArr[f] = fLHandP;
                    rHandPosArr[f] = fRHandP;
                    lHandRotArr[f] = fLHandR;
                    rHandRotArr[f] = fRHandR;
                    lElbowPoleArr[f] = fLElbow;
                    rElbowPoleArr[f] = fRElbow;
                    for (int m = 0; m < muscleCount; m++) muscles[m][f] = fMuscles[m];
                }
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "POLISH_FREEZE_BASE: Frozen all {0} frames to frame={1} (t={2:F3}s) BodyPos=({3:F4},{4:F4},{5:F4})",
                    numFrames, freezeIdx, freezeIdx / fps, fPos.x, fPos.y, fPos.z));
            }

            if (Mathf.Abs(hipsZScale - 1.0f) > 1e-4f)
            {
                float zMean = 0f;
                for (int f = 0; f < numFrames; f++) zMean += bodyPos[f].z;
                zMean /= numFrames;
                for (int f = 0; f < numFrames; f++)
                {
                    var p = bodyPos[f];
                    p.z = zMean + (p.z - zMean) * hipsZScale;
                    bodyPos[f] = p;
                }
            }

            // Capture source knee & planted hand positions BEFORE any hipsZMinShiftMeters remap
            // so planted knees & hands stay rock-solid on the floor while torso/hips shift forward
            float srcKneeZMean_hp = 0f;
            float srcKneeHalfW_hp = 0f;
            float srcKneeYMean_hp = 0f;
            var preRemapLHandPos = new Vector3[numFrames];
            var preRemapRHandPos = new Vector3[numFrames];
            bool hasPreRemapHands = false;
            if (lKnee != null && rKnee != null)
            {
                for (int f = 0; f < numFrames; f++)
                {
                    var hpK = BuildHumanPose(bodyPos[f], bodyRot[f], muscles, f, muscleCount);
                    handler.SetHumanPose(ref hpK);
                    srcKneeZMean_hp += 0.5f * (lKnee.position.z + rKnee.position.z);
                    srcKneeYMean_hp += 0.5f * (lKnee.position.y + rKnee.position.y);
                    srcKneeHalfW_hp += 0.5f * Mathf.Abs(rKnee.position.x - lKnee.position.x);
                    if (lHand != null && rHand != null)
                    {
                        preRemapLHandPos[f] = lHand.position;
                        preRemapRHandPos[f] = rHand.position;
                        hasPreRemapHands = true;
                    }
                }
                srcKneeZMean_hp /= numFrames;
                srcKneeYMean_hp /= numFrames;
                srcKneeHalfW_hp /= numFrames;
            }

            bool didZRemap = Mathf.Abs(hipsZMinShiftMeters) > 1e-5f || Mathf.Abs(hipsZMaxShiftMeters) > 1e-5f;
            if (didZRemap)
            {
                float zMin = float.PositiveInfinity, zMax = float.NegativeInfinity;
                for (int f = 0; f < numFrames; f++)
                {
                    if (bodyPos[f].z < zMin) zMin = bodyPos[f].z;
                    if (bodyPos[f].z > zMax) zMax = bodyPos[f].z;
                }
                float span = Mathf.Max(1e-5f, zMax - zMin);
                float newZMin = zMin + hipsZMinShiftMeters / animator.humanScale;
                float newZMax = zMax + hipsZMaxShiftMeters / animator.humanScale;
                for (int f = 0; f < numFrames; f++)
                {
                    float u = (bodyPos[f].z - zMin) / span;
                    var p = bodyPos[f];
                    p.z = Mathf.Lerp(newZMin, newZMax, u);
                    bodyPos[f] = p;
                }
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "POLISH_Z_REMAP: OrigBodyZ=[{0:F4}..{1:F4}] -> NewBodyZ=[{2:F4}..{3:F4}] (MinShift={4:+0.0;-0.0}mm MaxShift={5:+0.0;-0.0}mm humanScale={6:F4})",
                    zMin, zMax, newZMin, newZMax, hipsZMinShiftMeters * 1000f, hipsZMaxShiftMeters * 1000f, animator.humanScale));
            }

            // Optional soft hand lock toward cycle mean position (reduces hand slide on floor)
            if (handLockStrength > 0.001f)
            {
                Vector3 lMean = Vector3.zero, rMean = Vector3.zero;
                for (int f = 0; f < numFrames; f++) { lMean += lHandPosArr[f]; rMean += rHandPosArr[f]; }
                lMean /= numFrames; rMean /= numFrames;
                for (int f = 0; f < numFrames; f++)
                {
                    lHandPosArr[f] = Vector3.Lerp(lHandPosArr[f], lMean, handLockStrength);
                    rHandPosArr[f] = Vector3.Lerp(rHandPosArr[f], rMean, handLockStrength);
                }
            }

            // Locate spine/chest/head/neck muscle indices
            int mSpineFB = FindMuscle("Spine Front-Back");
            int mSpineLR = FindMuscle("Spine Left-Right");
            int mSpineTw = FindMuscle("Spine Twist Left-Right");
            int mChestFB = FindMuscle("Chest Front-Back");
            int mChestLR = FindMuscle("Chest Left-Right");
            int mChestTw = FindMuscle("Chest Twist Left-Right");

            // Compute mean of smoothed Spine/Chest Front-Back so scaling preserves mean or biases cleanly
            float meanSpineFB = 0f, meanChestFB = 0f;
            float meanSpineLR = 0f, meanChestLR = 0f, meanSpineTw = 0f, meanChestTw = 0f;
            for (int f = 0; f < numFrames; f++)
            {
                if (mSpineFB >= 0) meanSpineFB += muscles[mSpineFB][f];
                if (mChestFB >= 0) meanChestFB += muscles[mChestFB][f];
                if (mSpineLR >= 0) meanSpineLR += muscles[mSpineLR][f];
                if (mChestLR >= 0) meanChestLR += muscles[mChestLR][f];
                if (mSpineTw >= 0) meanSpineTw += muscles[mSpineTw][f];
                if (mChestTw >= 0) meanChestTw += muscles[mChestTw][f];
            }
            meanSpineFB /= numFrames; meanChestFB /= numFrames;
            meanSpineLR /= numFrames; meanChestLR /= numFrames;
            meanSpineTw /= numFrames; meanChestTw /= numFrames;

            // Compute smoothed original head pitch oscillation AND measure exact HumanPose-space anchors
            // (eliminates any coordinate-frame offset between PlayableGraph keepOriginalPosition and SetHumanPose!)
            var origHeadPitchRel = new float[numFrames];
            float origHeadPitchMean = 0f;
            Vector3 meanHeadPos_hp = Vector3.zero;
            Vector3 meanLHandLocalInHead = Vector3.zero;
            Vector3 meanRHandLocalInHead = Vector3.zero;
            Quaternion refLHandRotInHead = Quaternion.identity;
            Quaternion refRHandRotInHead = Quaternion.identity;
            bool hasRefHandInHead = false;
            float meanHipZ_hp = 0f;
            float floorYOffsetSum = 0f;
            for (int f = 0; f < numFrames; f++)
            {
                var hp = BuildHumanPose(bodyPos[f], bodyRot[f], muscles, f, muscleCount);
                handler.SetHumanPose(ref hp);
                Vector3 hFwd = head != null ? (head.rotation * headLocalFwd).normalized : Vector3.forward;
                float pitch = Mathf.Asin(Mathf.Clamp(hFwd.y, -1f, 1f)) * Mathf.Rad2Deg;
                origHeadPitchRel[f] = pitch;
                origHeadPitchMean += pitch;
                if (head != null) meanHeadPos_hp += head.position;

                if (lUpperLeg != null && rUpperLeg != null)
                    meanHipZ_hp += 0.5f * (lUpperLeg.position.z + rUpperLeg.position.z);
                if (lKnee != null && rKnee != null)
                    floorYOffsetSum += 0.5f * ((lKnee.position.y - samples[f].LKneePos.y) + (rKnee.position.y - samples[f].RKneePos.y));
                if (lHand != null && rHand != null)
                {
                    lHandPosArr[f] = (didZRemap && hasPreRemapHands) ? preRemapLHandPos[f] : lHand.position;
                    rHandPosArr[f] = (didZRemap && hasPreRemapHands) ? preRemapRHandPos[f] : rHand.position;
                    lHandRotArr[f] = lHand.rotation;
                    rHandRotArr[f] = rHand.rotation;
                    if (head != null)
                    {
                        meanLHandLocalInHead += head.InverseTransformPoint(lHand.position);
                        meanRHandLocalInHead += head.InverseTransformPoint(rHand.position);
                        if (!hasRefHandInHead)
                        {
                            refLHandRotInHead = Quaternion.Inverse(head.rotation) * lHand.rotation;
                            refRHandRotInHead = Quaternion.Inverse(head.rotation) * rHand.rotation;
                            hasRefHandInHead = true;
                        }
                    }
                    if (lLowerArm != null && lUpperArm != null)
                        lElbowPoleArr[f] = lLowerArm.position - 0.5f * (lUpperArm.position + lHand.position);
                    if (rLowerArm != null && rUpperArm != null)
                        rElbowPoleArr[f] = rLowerArm.position - 0.5f * (rUpperArm.position + rHand.position);
                }
            }
            origHeadPitchMean /= numFrames;
            meanHeadPos_hp /= numFrames;
            meanLHandLocalInHead /= numFrames;
            meanRHandLocalInHead /= numFrames;
            for (int f = 0; f < numFrames; f++) origHeadPitchRel[f] -= origHeadPitchMean;
            meanHipZ_hp /= numFrames;
            float floorY_hp = floorYOffsetSum / numFrames;

            if (handLockStrength > 0.001f)
            {
                Vector3 lMean = Vector3.zero, rMean = Vector3.zero;
                for (int f = 0; f < numFrames; f++) { lMean += lHandPosArr[f]; rMean += rHandPosArr[f]; }
                lMean /= numFrames; rMean /= numFrames;
                for (int f = 0; f < numFrames; f++)
                {
                    lHandPosArr[f] = Vector3.Lerp(lHandPosArr[f], lMean, handLockStrength);
                    rHandPosArr[f] = Vector3.Lerp(rHandPosArr[f], rMean, handLockStrength);
                }
            }

            float fixedKneeZ = kneelKneeBackOffset < 0f ? srcKneeZMean_hp : (meanHipZ_hp - kneelKneeBackOffset);
            float fixedKneeY_hp = kneelKneeY < 0f ? srcKneeYMean_hp : (floorY_hp + kneelKneeY);
            float activeKneeHalfW = kneelKneeHalfWidth < 0f ? srcKneeHalfW_hp : kneelKneeHalfWidth;
            float fixedFootY_hp = floorY_hp + (kneelFootTargetY >= 0f ? kneelFootTargetY : 0.065f);
            float handFloorY_hp = handTargetYFloor >= 0f ? (floorY_hp + handTargetYFloor) : -1f;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "POLISH_CLIP_DIAG: HPFrame meanHipZ={0:F4} floorY_hp={1:+0.0000;-0.0000} fixedKneeZ={2:F4} fixedKneeY_hp={3:F4} fixedFootY_hp={4:F4} kneeHalfW={5:F4}",
                meanHipZ_hp, floorY_hp, fixedKneeZ, fixedKneeY_hp, fixedFootY_hp, activeKneeHalfW));
            if (lUpperArm != null && rUpperArm != null)
            {
                var hp0 = BuildHumanPose(bodyPos[0], bodyRot[0], muscles, 0, muscleCount);
                handler.SetHumanPose(ref hp0);
                float lDist0 = Vector3.Distance(lUpperArm.position, lHandPosArr[0]);
                float rDist0 = Vector3.Distance(rUpperArm.position, rHandPosArr[0]);
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "POLISH_ARM_GEOM: LShoulder=({0:F3},{1:F3},{2:F3}) LHand=({3:F3},{4:F3},{5:F3}) LDist={6:F3}/{7:F3}({8:F3}) | RShoulder=({9:F3},{10:F3},{11:F3}) RHand=({12:F3},{13:F3},{14:F3}) RDist={15:F3}/{16:F3}({17:F3})",
                    lUpperArm.position.x, lUpperArm.position.y, lUpperArm.position.z,
                    lHandPosArr[0].x, lHandPosArr[0].y, lHandPosArr[0].z, lDist0, lArmLen1 + lArmLen2, lDist0 / (lArmLen1 + lArmLen2),
                    rUpperArm.position.x, rUpperArm.position.y, rUpperArm.position.z,
                    rHandPosArr[0].x, rHandPosArr[0].y, rHandPosArr[0].z, rDist0, rArmLen1 + rArmLen2, rDist0 / (rArmLen1 + rArmLen2)));
            }

            // Mean bodyRotation for optional constant-height pure horizontal fore-aft grind mode
            Quaternion meanBodyRot = Quaternion.identity;
            {
                float qx = 0f, qy = 0f, qz = 0f, qw = 0f;
                for (int f = 0; f < numFrames; f++)
                {
                    Quaternion q = bodyRot[f];
                    if (f > 0 && Quaternion.Dot(q, bodyRot[0]) < 0f) q = Negate(q);
                    qx += q.x; qy += q.y; qz += q.z; qw += q.w;
                }
                float mag = Mathf.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
                meanBodyRot = mag > 1e-6f ? new Quaternion(qx / mag, qy / mag, qz / mag, qw / mag) : bodyRot[0];
            }

            // Step 3 + 4: Apply torso/lumbar adjustment, leg kneeling IK / preservation, analytical 2-bone Arm IK, and Look-Forward Head/Neck solver
            var outPoses = new HumanPose[numFrames];
            float maxArmReachRatioObserved = 0f;
            float minContactYObserved = float.PositiveInfinity;
            float minChestRollDeg = float.PositiveInfinity;
            float maxChestRollDeg = float.NegativeInfinity;

            for (int f = 0; f < numFrames; f++)
            {
                // First evaluate the smoothed base pose so we can capture world leg rotations before Hips pitch change
                Quaternion savedLUpperLegRot = Quaternion.identity, savedRUpperLegRot = Quaternion.identity;
                if (preserveLegsOnHipsPitch && Math.Abs(hipsPitchDeltaDeg) > 1e-4f)
                {
                    var baseHp = BuildHumanPose(bodyPos[f], bodyRot[f], muscles, f, muscleCount);
                    handler.SetHumanPose(ref baseHp);
                    if (lUpperLeg != null) savedLUpperLegRot = lUpperLeg.rotation;
                    if (rUpperLeg != null) savedRUpperLegRot = rUpperLeg.rotation;
                }

                // Adjust Hips world pitch & Y offset (+ optional periodic orbit / sway derivation)
                float orbitPhaseRad = (2f * Mathf.PI * orbitCycles * f / numFrames) + orbitPhaseDeg * Mathf.Deg2Rad;
                float orbitSin = Mathf.Sin(orbitPhaseRad);
                float orbitCos = Mathf.Cos(orbitPhaseRad);

                Quaternion rot = lockConstantHeight ? meanBodyRot : bodyRot[f];
                if (Mathf.Abs(hipsPitchDeltaDeg) > 1e-4f)
                {
                    // Positive hipsPitchDeltaDeg pitches torso UP (rotates around world -X in Unity LH)
                    rot = Quaternion.AngleAxis(-hipsPitchDeltaDeg, Vector3.right) * rot;
                }
                if (Mathf.Abs(hipsRollAmpDeg) > 1e-4f)
                {
                    // Gentle pelvic roll coupled with lateral sway (around world Z)
                    rot = Quaternion.AngleAxis(-hipsRollAmpDeg * orbitSin, Vector3.forward) * rot;
                }
                if (Mathf.Abs(hipsYawAmpDeg) > 1e-4f)
                {
                    // Gentle pelvic yaw coupled with circular orbit (around world Y)
                    rot = Quaternion.AngleAxis(hipsYawAmpDeg * orbitSin, Vector3.up) * rot;
                }
                float pivotLatM = 0f;
                float pivotDropY = 0f;
                if (Mathf.Abs(cleavagePivotRadiusMeters) > 1e-4f && Mathf.Abs(spineAxisTwistDeg) > 1e-4f)
                {
                    float twistRad = (spineAxisTwistDeg * orbitSin) * Mathf.Deg2Rad;
                    pivotLatM = -cleavagePivotRadiusMeters * Mathf.Sin(twistRad);
                    pivotDropY = -cleavagePivotDropGain * cleavagePivotRadiusMeters * (1f - Mathf.Cos(twistRad));
                }
                Vector3 pos = bodyPos[f] + new Vector3(
                    (hipsLateralAmpMeters * orbitSin + pivotLatM) / animator.humanScale,
                    (hipsYOffsetMeters + hipsVerticalWaveAmpMeters * orbitCos + pivotDropY) / animator.humanScale,
                    0f);

                var mArr = new float[muscleCount];
                for (int m = 0; m < muscleCount; m++) mArr[m] = muscles[m][f];

                // Adjust Spine & Chest Front-Back (reduce lumbar arch / lift upper torso)
                if (mSpineFB >= 0)
                {
                    float baseVal = lockConstantHeight ? meanSpineFB : mArr[mSpineFB];
                    float val = meanSpineFB * spineFrontBackScale + (baseVal - meanSpineFB) * spineFrontBackScale + spineFrontBackBias;
                    mArr[mSpineFB] = Mathf.Clamp(val, -1.0f, 1.0f);
                }
                if (mChestFB >= 0)
                {
                    float baseVal = lockConstantHeight ? meanChestFB : mArr[mChestFB];
                    float val = meanChestFB * chestFrontBackScale + (baseVal - meanChestFB) * chestFrontBackScale + chestFrontBackBias;
                    mArr[mChestFB] = Mathf.Clamp(val, -1.0f, 1.0f);
                }
                if (centerTorsoLateral > 0.001f)
                {
                    if (mSpineLR >= 0) mArr[mSpineLR] -= meanSpineLR * centerTorsoLateral;
                    if (mChestLR >= 0) mArr[mChestLR] -= meanChestLR * centerTorsoLateral;
                    if (mSpineTw >= 0) mArr[mSpineTw] -= meanSpineTw * centerTorsoLateral;
                    if (mChestTw >= 0) mArr[mChestTw] -= meanChestTw * centerTorsoLateral;
                }
                if (Mathf.Abs(torsoLateralSwayAmp) > 1e-4f)
                {
                    if (mSpineLR >= 0) mArr[mSpineLR] = Mathf.Clamp(mArr[mSpineLR] + torsoLateralSwayAmp * 0.55f * orbitSin, -1.0f, 1.0f);
                    if (mChestLR >= 0) mArr[mChestLR] = Mathf.Clamp(mArr[mChestLR] + torsoLateralSwayAmp * 0.45f * orbitSin, -1.0f, 1.0f);
                }
                if (Mathf.Abs(torsoTwistAmp) > 1e-4f)
                {
                    if (mSpineTw >= 0) mArr[mSpineTw] = Mathf.Clamp(mArr[mSpineTw] + torsoTwistAmp * 0.45f * orbitSin, -1.0f, 1.0f);
                    if (mChestTw >= 0) mArr[mChestTw] = Mathf.Clamp(mArr[mChestTw] + torsoTwistAmp * 0.55f * orbitSin, -1.0f, 1.0f);
                }

                var hp = new HumanPose { bodyPosition = pos, bodyRotation = rot, muscles = mArr };
                handler.SetHumanPose(ref hp);

                if (enableKneelLegIK && lUpperLeg != null && rUpperLeg != null && lKnee != null && rKnee != null && lFoot != null && rFoot != null)
                {
                    // Adjust Hips height along rigid femur constraint:
                    //   - lockConstantHeight=false: fixed knee Z -> hips follow circular femur arc
                    //   - lockConstantHeight=true:  constant hips Y (zero vertical bobbing!) -> knees glide flat on floor at constant dz behind hips
                    float avgThighLen = 0.5f * (lThighLen + rThighLen);
                    float hipCurY = 0.5f * (lUpperLeg.position.y + rUpperLeg.position.y);
                    float hipCurZ = 0.5f * (lUpperLeg.position.z + rUpperLeg.position.z);
                    float dx = 0.5f * (Mathf.Abs(lUpperLeg.position.x - (-activeKneeHalfW)) + Mathf.Abs(rUpperLeg.position.x - activeKneeHalfW));
                    float maxHoriz = avgThighLen * 0.92f;
                    float frameKneeZ = lockConstantHeight ? (hipCurZ - kneelKneeBackOffset) : fixedKneeZ;
                    float dz = hipCurZ - frameKneeZ;
                    float horizSq = Mathf.Min(dz * dz + dx * dx, maxHoriz * maxHoriz);
                    float desiredHipY = fixedKneeY_hp + Mathf.Sqrt(Mathf.Max(1e-4f, avgThighLen * avgThighLen - horizSq));
                    float dyShift = (desiredHipY + pivotDropY) - hipCurY;
                    hp.bodyPosition += new Vector3(0f, dyShift / animator.humanScale, 0f);
                    handler.SetHumanPose(ref hp);

                    // Orient Left & Right thighs to floor knees, shins flat back to floor feet, ankles smoothly plantarflexed
                    float footHalfW = Mathf.Max(0.045f, activeKneeHalfW - 0.018f);
                    SolveKneelingFixedLeg(lUpperLeg, lKnee, lFoot, invRestLUpperLeg, invRestLLowerLeg, invRestLFoot,
                        new Vector3(-activeKneeHalfW, fixedKneeY_hp, frameKneeZ), fixedFootY_hp, -footHalfW, lShinLen);
                    SolveKneelingFixedLeg(rUpperLeg, rKnee, rFoot, invRestRUpperLeg, invRestRLowerLeg, invRestRFoot,
                        new Vector3(activeKneeHalfW, fixedKneeY_hp, frameKneeZ), fixedFootY_hp, footHalfW, rShinLen);
                }
                else
                {
                    // Keep lower body planted on floor by preserving world upper-leg orientation after Hips pitch
                    if (preserveLegsOnHipsPitch && Math.Abs(hipsPitchDeltaDeg) > 1e-4f)
                    {
                        if (lUpperLeg != null) lUpperLeg.rotation = savedLUpperLegRot;
                        if (rUpperLeg != null) rUpperLeg.rotation = savedRUpperLegRot;
                    }

                    // Optional kneeling shin settle: gently lower shins so insteps/feet rest cleanly near floor while knees stay planted
                    if (kneelFootTargetY >= 0f && lKnee != null && lFoot != null && rKnee != null && rFoot != null)
                    {
                        SettleShinToFloorHeight(lKnee, lFoot, kneelFootTargetY);
                        SettleShinToFloorHeight(rKnee, rFoot, kneelFootTargetY);
                    }
                }

                // Optional direct Spine-Axis Torso Twist (rolls Spine + Chest around anatomical spine axis)
                float frameTwistDeg = 0f;
                if (Mathf.Abs(spineAxisTwistDeg) > 1e-4f && spine != null && chest != null)
                {
                    Vector3 spineAxis = (chest.position - spine.position);
                    if (spineAxis.sqrMagnitude < 1e-6f) spineAxis = Vector3.forward;
                    else spineAxis.Normalize();

                    // Remove any small residual base roll when centerTorsoLateral is active so L/R twist is perfectly symmetric
                    float baseRollCancelDeg = 0f;
                    if (centerTorsoLateral > 0.001f)
                    {
                        Vector3 baseCRight = chest.TransformDirection(chestLocalRight);
                        float baseRoll = Mathf.Asin(Mathf.Clamp(baseCRight.y, -1f, 1f)) * Mathf.Rad2Deg;
                        baseRollCancelDeg = -baseRoll * Mathf.Clamp01(centerTorsoLateral);
                    }

                    frameTwistDeg = spineAxisTwistDeg * orbitSin + baseRollCancelDeg;
                    float sShare = Mathf.Clamp(spineTwistShare, 0.1f, 0.7f);
                    float spineDeg = frameTwistDeg * sShare;
                    float chestDeg = frameTwistDeg * (1f - sShare);
                    spine.rotation = Quaternion.AngleAxis(spineDeg, spineAxis) * spine.rotation;
                    chest.rotation = Quaternion.AngleAxis(chestDeg, spineAxis) * chest.rotation;

                    // Subtle counter-roll on clavicles/shoulders so the raised arm keeps comfortable floor reach
                    // while the lowered arm bends cleanly at the elbow without jamming into the floor
                    if (Mathf.Abs(shoulderCounterRollRatio) > 1e-4f)
                    {
                        float shCounterDeg = -frameTwistDeg * shoulderCounterRollRatio;
                        Quaternion shCounter = Quaternion.AngleAxis(shCounterDeg, spineAxis);
                        if (lShoulder != null) lShoulder.rotation = shCounter * lShoulder.rotation;
                        if (rShoulder != null) rShoulder.rotation = shCounter * rShoulder.rotation;
                    }
                }

                // Analytical 2-bone Arm IK so hands stay naturally planted on the floor even when upper body rises
                if (enableArmIK && lUpperArm != null && lLowerArm != null && lHand != null && rUpperArm != null && rLowerArm != null && rHand != null)
                {
                    Vector3 lTarget = lHandPosArr[f] + new Vector3(0f, 0f, handTargetZShift);
                    Vector3 rTarget = rHandPosArr[f] + new Vector3(0f, 0f, handTargetZShift);
                    if (Mathf.Abs(handTargetXScale - 1.0f) > 1e-4f)
                    {
                        float midX = 0.5f * (lTarget.x + rTarget.x);
                        lTarget.x = midX + (lTarget.x - midX) * handTargetXScale;
                        rTarget.x = midX + (rTarget.x - midX) * handTargetXScale;
                    }
                    if (handTargetYFloor >= 0f)
                    {
                        lTarget.y = handFloorY_hp;
                        rTarget.y = handFloorY_hp;
                    }

                    if (autoClavicleReachAssist)
                    {
                        float comfortRatio = Mathf.Min(armIKMaxReachRatio - 0.015f, 0.945f);
                        if (lShoulder != null)
                        {
                            float needL = Vector3.Distance(lUpperArm.position, lTarget) - (lArmLen1 + lArmLen2) * comfortRatio;
                            if (needL > 0.0005f)
                            {
                                float clavLen = Mathf.Max(0.055f, Vector3.Distance(lShoulder.position, lUpperArm.position));
                                float dropDeg = Mathf.Clamp((needL / clavLen) * Mathf.Rad2Deg * 1.25f, 0f, 24f);
                                Vector3 curDir = (lUpperArm.position - lShoulder.position).normalized;
                                Vector3 downAxis = Vector3.Cross(curDir, Vector3.down);
                                if (downAxis.sqrMagnitude > 1e-6f)
                                    lShoulder.rotation = Quaternion.AngleAxis(dropDeg, downAxis.normalized) * lShoulder.rotation;
                            }
                        }
                        if (rShoulder != null)
                        {
                            float needR = Vector3.Distance(rUpperArm.position, rTarget) - (rArmLen1 + rArmLen2) * comfortRatio;
                            if (needR > 0.0005f)
                            {
                                float clavLen = Mathf.Max(0.055f, Vector3.Distance(rShoulder.position, rUpperArm.position));
                                float dropDeg = Mathf.Clamp((needR / clavLen) * Mathf.Rad2Deg * 1.25f, 0f, 24f);
                                Vector3 curDir = (rUpperArm.position - rShoulder.position).normalized;
                                Vector3 downAxis = Vector3.Cross(curDir, Vector3.down);
                                if (downAxis.sqrMagnitude > 1e-6f)
                                    rShoulder.rotation = Quaternion.AngleAxis(dropDeg, downAxis.normalized) * rShoulder.rotation;
                            }
                        }
                    }

                    Vector3 lPole = lElbowPoleArr[f];
                    Vector3 rPole = rElbowPoleArr[f];
                    if (Mathf.Abs(frameTwistDeg) > 1e-3f)
                    {
                        // Nudge bending elbow slightly outward & back so bent arm looks natural and clears torso
                        float twistNorm = Mathf.Clamp(frameTwistDeg / 45f, -1.5f, 1.5f);
                        if (twistNorm > 0f) lPole += new Vector3(-0.08f * twistNorm, 0.02f * twistNorm, -0.05f * twistNorm);
                        else rPole += new Vector3(0.08f * (-twistNorm), 0.02f * (-twistNorm), -0.05f * (-twistNorm));
                    }

                    // Keep target within reachable arm radius so elbows never hyperextend
                    float lRatio = SolveTwoBoneArmIK(lUpperArm, lLowerArm, lHand, lTarget, lPole, lHandRotArr[f], lArmLen1, lArmLen2, armIKMaxReachRatio);
                    float rRatio = SolveTwoBoneArmIK(rUpperArm, rLowerArm, rHand, rTarget, rPole, rHandRotArr[f], rArmLen1, rArmLen2, armIKMaxReachRatio);
                    maxArmReachRatioObserved = Mathf.Max(maxArmReachRatioObserved, Mathf.Max(lRatio, rRatio));
                }

                // World-space Look-Forward solver on Neck + Head (with optional world-position lock via Neck pivot!)
                if (enableLookForward && head != null)
                {
                    float desiredPitch = headTargetPitchDeg + origHeadPitchRel[f] * headKeepMotionRatio;
                    float desiredHeadRoll = frameTwistDeg * headRollFollowRatio;
                    Quaternion desiredCanonRot = Quaternion.Euler(-desiredPitch, headTargetYawDeg, desiredHeadRoll);
                    Quaternion desiredHeadWorldRot = desiredCanonRot * headLocalToCanon;

                    if (lockHeadWorldPosition && neck != null)
                    {
                        Vector3 curNeckToHead = head.position - neck.position;
                        Vector3 desNeckToHead = meanHeadPos_hp - neck.position;
                        if (curNeckToHead.sqrMagnitude > 1e-6f && desNeckToHead.sqrMagnitude > 1e-6f)
                        {
                            Quaternion qPos = Quaternion.FromToRotation(curNeckToHead.normalized, desNeckToHead.normalized);
                            qPos.ToAngleAxis(out float posDeg, out Vector3 posAxis);
                            if (posDeg > 180f) posDeg -= 360f;
                            if (!float.IsNaN(posAxis.x) && posAxis.sqrMagnitude > 1e-6f && Mathf.Abs(posDeg) > 1e-3f)
                            {
                                float clampedPosDeg = Mathf.Clamp(posDeg, -35f, 35f);
                                neck.rotation = Quaternion.AngleAxis(clampedPosDeg, posAxis.normalized) * neck.rotation;
                            }
                        }
                        head.rotation = desiredHeadWorldRot;
                    }
                    else
                    {
                        Quaternion curHeadRot = head.rotation;
                        Quaternion deltaWorld = desiredHeadWorldRot * Quaternion.Inverse(curHeadRot);
                        deltaWorld.ToAngleAxis(out float angleDeg, out Vector3 axis);
                        if (angleDeg > 180f) angleDeg -= 360f;
                        if (!float.IsNaN(axis.x) && axis.sqrMagnitude > 1e-6f && Mathf.Abs(angleDeg) > 1e-3f)
                        {
                            axis.Normalize();
                            if (neck != null && headNeckShare > 0.01f)
                            {
                                float neckDeg = angleDeg * Mathf.Clamp01(headNeckShare);
                                neck.rotation = Quaternion.AngleAxis(neckDeg, axis) * neck.rotation;
                            }
                            // Recompute exact remaining delta for Head
                            Quaternion remDelta = desiredHeadWorldRot * Quaternion.Inverse(head.rotation);
                            remDelta.ToAngleAxis(out float remDeg, out Vector3 remAxis);
                            if (remDeg > 180f) remDeg -= 360f;
                            if (!float.IsNaN(remAxis.x) && remAxis.sqrMagnitude > 1e-6f)
                            {
                                remAxis.Normalize();
                                head.rotation = Quaternion.AngleAxis(remDeg, remAxis) * head.rotation;
                            }
                        }
                    }
                }

                // Optional head-locked hands (for hands-behind-head poses so hands never clip/float when head is fixed!)
                if (lockHandsToHead && head != null && hasRefHandInHead &&
                    lUpperArm != null && lLowerArm != null && lHand != null &&
                    rUpperArm != null && rLowerArm != null && rHand != null)
                {
                    Vector3 lTargetH = head.TransformPoint(meanLHandLocalInHead);
                    Vector3 rTargetH = head.TransformPoint(meanRHandLocalInHead);
                    Quaternion lRotH = head.rotation * refLHandRotInHead;
                    Quaternion rRotH = head.rotation * refRHandRotInHead;
                    float lRatioH = SolveTwoBoneArmIK(lUpperArm, lLowerArm, lHand, lTargetH, lElbowPoleArr[f], lRotH, lArmLen1, lArmLen2, armIKMaxReachRatio);
                    float rRatioH = SolveTwoBoneArmIK(rUpperArm, rLowerArm, rHand, rTargetH, rElbowPoleArr[f], rRotH, rArmLen1, rArmLen2, armIKMaxReachRatio);
                    maxArmReachRatioObserved = Mathf.Max(maxArmReachRatioObserved, Mathf.Max(lRatioH, rRatioH));
                }

                // Re-read exact HumanPose (automatically respects Humanoid muscle limits!)
                var finalHp = new HumanPose();
                handler.GetHumanPose(ref finalHp);

                // Re-apply once to measure actual clamped contact heights
                handler.SetHumanPose(ref finalHp);
                if (lKnee != null) minContactYObserved = Mathf.Min(minContactYObserved, lKnee.position.y);
                if (rKnee != null) minContactYObserved = Mathf.Min(minContactYObserved, rKnee.position.y);
                if (lHand != null) minContactYObserved = Mathf.Min(minContactYObserved, lHand.position.y);
                if (rHand != null) minContactYObserved = Mathf.Min(minContactYObserved, rHand.position.y);
                if (lFoot != null) minContactYObserved = Mathf.Min(minContactYObserved, lFoot.position.y);
                if (rFoot != null) minContactYObserved = Mathf.Min(minContactYObserved, rFoot.position.y);
                if (chest != null)
                {
                    Vector3 cRight = chest.TransformDirection(chestLocalRight);
                    float cRoll = Mathf.Asin(Mathf.Clamp(cRight.y, -1f, 1f)) * Mathf.Rad2Deg;
                    minChestRollDeg = Mathf.Min(minChestRollDeg, cRoll);
                    maxChestRollDeg = Mathf.Max(maxChestRollDeg, cRoll);
                }

                outPoses[f] = new HumanPose
                {
                    bodyPosition = finalHp.bodyPosition,
                    bodyRotation = finalHp.bodyRotation,
                    muscles = (float[])finalHp.muscles.Clone()
                };
            }

            if (Mathf.Abs(spineAxisTwistDeg) > 1e-4f)
            {
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "POLISH_TWIST_DIAG: Target=+-{0:F1}deg ActualChestRoll=[{1:+0.0;-0.0}..{2:+0.0;-0.0}]deg MaxArmReachRatio={3:F3}",
                    spineAxisTwistDeg, minChestRollDeg, maxChestRollDeg, maxArmReachRatioObserved));
            }

            // Optional constant vertical shift so lowest contact sits cleanly at targetMinContactY (never adds per-frame jitter!)
            if (groundLowestContact && minContactYObserved < float.PositiveInfinity)
            {
                float dyMeters = targetMinContactY - minContactYObserved;
                float dyBody = dyMeters / animator.humanScale;
                for (int f = 0; f < numFrames; f++)
                {
                    var p = outPoses[f];
                    p.bodyPosition += new Vector3(0f, dyBody, 0f);
                    outPoses[f] = p;
                }
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "POLISH_CLIP_DIAG: Applied constant grounding shift dy={0:+0.0000;-0.0000}m (minContactY {1:F4} -> {2:F4})",
                    dyMeters, minContactYObserved, targetMinContactY));
            }

            // Light final periodic polish pass on output poses to guarantee zero clamp-kinks from IK/Head limits
            {
                var fp = new Vector3[numFrames];
                var fr = new Quaternion[numFrames];
                var fm = new float[muscleCount][];
                for (int m = 0; m < muscleCount; m++) fm[m] = new float[numFrames];
                for (int f = 0; f < numFrames; f++)
                {
                    fp[f] = outPoses[f].bodyPosition;
                    fr[f] = outPoses[f].bodyRotation;
                    if (f > 0 && Quaternion.Dot(fr[f], fr[0]) < 0f) fr[f] = Negate(fr[f]);
                    for (int m = 0; m < muscleCount; m++) fm[m][f] = outPoses[f].muscles[m];
                }
                fp = SmoothPeriodicVec3(fp, 1.2f);
                fr = SmoothPeriodicQuat(fr, 1.2f);
                for (int m = 0; m < muscleCount; m++) fm[m] = SmoothPeriodicFloat(fm[m], 1.2f);
                for (int f = 0; f < numFrames; f++)
                {
                    var hp = outPoses[f];
                    hp.bodyPosition = fp[f];
                    hp.bodyRotation = fr[f];
                    for (int m = 0; m < muscleCount; m++) hp.muscles[m] = fm[m][f];
                    outPoses[f] = hp;
                }
            }

            // Step 5: Write clean standalone Humanoid AnimationClip (.anim) with periodic seamless loop closure
            EnsureAssetFolder(outputFolder);
            string outAnimPath = $"{outputFolder.TrimEnd('/')}/{clipName}.anim";
            var outClip = new AnimationClip { name = clipName, frameRate = fps };

            // Ensure consistent quaternion hemisphere across 0..numFrames (frame numFrames == frame 0 for seamless loop)
            var qOut = new Quaternion[numFrames + 1];
            var pOut = new Vector3[numFrames + 1];
            for (int f = 0; f < numFrames; f++)
            {
                pOut[f] = outPoses[f].bodyPosition;
                qOut[f] = outPoses[f].bodyRotation;
                if (f > 0 && Quaternion.Dot(qOut[f], qOut[f - 1]) < 0f)
                    qOut[f] = Negate(qOut[f]);
            }
            pOut[numFrames] = pOut[0];
            qOut[numFrames] = Quaternion.Dot(qOut[0], qOut[numFrames - 1]) < 0f ? Negate(qOut[0]) : qOut[0];

            SetPeriodicCurve(outClip, "RootT.x", numFrames, fps, f => pOut[f].x);
            SetPeriodicCurve(outClip, "RootT.y", numFrames, fps, f => pOut[f].y);
            SetPeriodicCurve(outClip, "RootT.z", numFrames, fps, f => pOut[f].z);
            SetPeriodicCurve(outClip, "RootQ.x", numFrames, fps, f => qOut[f].x);
            SetPeriodicCurve(outClip, "RootQ.y", numFrames, fps, f => qOut[f].y);
            SetPeriodicCurve(outClip, "RootQ.z", numFrames, fps, f => qOut[f].z);
            SetPeriodicCurve(outClip, "RootQ.w", numFrames, fps, f => qOut[f].w);

            string[] muscleNames = HumanTrait.MuscleName;
            for (int m = 0; m < muscleCount; m++)
            {
                int mIdx = m;
                SetPeriodicCurve(outClip, muscleNames[mIdx], numFrames, fps, f => outPoses[f % numFrames].muscles[mIdx]);
            }

            var settings = AnimationUtility.GetAnimationClipSettings(srcClip);
            settings.loopTime = true;
            settings.loopBlend = true;
            settings.loopBlendOrientation = true;
            settings.loopBlendPositionY = true;
            settings.loopBlendPositionXZ = true;
            settings.keepOriginalOrientation = true;
            settings.keepOriginalPositionY = true;
            settings.keepOriginalPositionXZ = true;
            settings.heightFromFeet = false;
            settings.level = 0f;
            AnimationUtility.SetAnimationClipSettings(outClip, settings);

            // Closed-loop synchronization of Humanoid IK goal curves (LeftFootT/Q, RightFootT/Q) so Unity's default
            // applyFootIK=true matches the exact FK kneeling pose to < 1mm (prevents feet collapsing to Root origin!)
            if (syncFootIK && lFoot != null && rFoot != null)
            {
                SyncFootIKGoalsClosedLoop(animator, handler, srcClip, outClip, numFrames, fps, lKnee, rKnee, lFoot, rFoot);
            }

            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(outAnimPath) != null)
                AssetDatabase.DeleteAsset(outAnimPath);
            AssetDatabase.CreateAsset(outClip, outAnimPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            savedClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(outAnimPath);
            if (savedClip == null || !savedClip.isHumanMotion)
                throw new InvalidOperationException($"Saved polished clip failed Humanoid check: {outAnimPath}");

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "POLISH_CLIP_DIAG: Saved={0} Frames={1} FPS={2:F1} SmoothSigma={3:F2}x{4} MaxArmReachRatio={5:F3}",
                outAnimPath, numFrames, fps, smoothSigmaFrames, smoothPasses, maxArmReachRatioObserved));
            }
            finally
            {
                handler?.Dispose();
                animator.enabled = prevEnabled;
                animator.applyRootMotion = prevRootMotion;
                animator.cullingMode = prevCulling;
            }

            // Run full diagnostics on the saved polished clip!
            RunDetailedDiagnostics(charGo, animator, savedClip, "POLISHED", matsWithTex, totalMats, errShaders);
        }

        private static void RunDetailedDiagnostics(
            GameObject charGo,
            Animator animator,
            AnimationClip clip,
            string tag,
            int matsWithTex,
            int totalMats,
            int errShaders)
        {
            bool prevEnabled = animator.enabled;
            bool prevRootMotion = animator.applyRootMotion;
            AnimatorCullingMode prevCulling = animator.cullingMode;
            animator.enabled = true;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            Transform neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            Transform lShoulder = animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
            Transform rShoulder = animator.GetBoneTransform(HumanBodyBones.RightShoulder);
            Transform lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            Transform lUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform rUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            Transform lKnee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform rKnee = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            Transform lFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            Transform lToes = animator.GetBoneTransform(HumanBodyBones.LeftToes);
            Transform rToes = animator.GetBoneTransform(HumanBodyBones.RightToes);
            Transform lUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform rUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform lLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform rLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);

            // Measure T-pose canonical local axes for Hips, Spine, Chest, Head
            using (var handler = new HumanPoseHandler(animator.avatar, animator.transform))
            {
                var tp = new HumanPose { bodyPosition = new Vector3(0, 1, 0), bodyRotation = Quaternion.identity, muscles = new float[HumanTrait.MuscleCount] };
                handler.SetHumanPose(ref tp);
            }
            Vector3 hipsLocalUp = hips != null ? hips.InverseTransformDirection(animator.transform.up).normalized : Vector3.up;
            Vector3 spineLocalUp = spine != null ? spine.InverseTransformDirection(animator.transform.up).normalized : Vector3.up;
            Vector3 chestLocalUp = chest != null ? chest.InverseTransformDirection(animator.transform.up).normalized : Vector3.up;
            Vector3 headLocalFwd = head != null ? head.InverseTransformDirection(animator.transform.forward).normalized : Vector3.forward;
            Vector3 headLocalUp = head != null ? head.InverseTransformDirection(animator.transform.up).normalized : Vector3.up;
            Vector3 chestLocalRight = chest != null ? chest.InverseTransformDirection(animator.transform.right).normalized : Vector3.right;
            Vector3 headLocalRight = head != null ? head.InverseTransformDirection(animator.transform.right).normalized : Vector3.right;
            float armFullLen = (lUpperArm != null && lLowerArm != null && lHand != null)
                ? Vector3.Distance(lUpperArm.position, lLowerArm.position) + Vector3.Distance(lLowerArm.position, lHand.position)
                : 0.48f;
            float rArmFullLen = (rUpperArm != null && rLowerArm != null && rHand != null)
                ? Vector3.Distance(rUpperArm.position, rLowerArm.position) + Vector3.Distance(rLowerArm.position, rHand.position)
                : armFullLen;
            float thighLen = (lUpperLeg != null && lKnee != null) ? Vector3.Distance(lUpperLeg.position, lKnee.position) : 0.33f;
            float shinLen = (lKnee != null && lFoot != null) ? Vector3.Distance(lKnee.position, lFoot.position) : 0.33f;

            float fps = clip.frameRate > 1f ? clip.frameRate : 30f;
            int n = Mathf.Max(8, Mathf.RoundToInt(clip.length * fps));

            var hipsPos = new Vector3[n];
            var chestPos = new Vector3[n];
            var headPos = new Vector3[n];
            var lHandPos = new Vector3[n];
            var rHandPos = new Vector3[n];
            var headRot = new Quaternion[n];
            var chestRot = new Quaternion[n];
            var lKneePos = new Vector3[n];
            var rKneePos = new Vector3[n];
            var lFootPos = new Vector3[n];
            var rFootPos = new Vector3[n];
            var lToesPos = new Vector3[n];
            var rToesPos = new Vector3[n];
            var lHipPos = new Vector3[n];
            var rHipPos = new Vector3[n];

            float hipsPitchSum = 0f, spinePitchSum = 0f, chestPitchSum = 0f, lumbarArchSum = 0f;
            float lumbarArchMin = float.PositiveInfinity, lumbarArchMax = float.NegativeInfinity;
            float headPitchSum = 0f, headPitchMin = float.PositiveInfinity, headPitchMax = float.NegativeInfinity;
            float headYawSum = 0f, headYawAbsMax = 0f, headRollAbsMax = 0f;
            float hipsMinY = float.PositiveInfinity, hipsMaxY = float.NegativeInfinity;
            float hipsMinZ = float.PositiveInfinity, hipsMaxZ = float.NegativeInfinity;
            float chestMinY = float.PositiveInfinity, chestMaxY = float.NegativeInfinity;
            float headMinY = float.PositiveInfinity, headMaxY = float.NegativeInfinity;
            float minKneeY = float.PositiveInfinity, minHandY = float.PositiveInfinity, minFootY = float.PositiveInfinity;
            float maxHandY = float.NegativeInfinity, maxArmReach = 0f;
            float shoulderMinY = float.PositiveInfinity, shoulderMaxY = float.NegativeInfinity, shoulderYSum = 0f;
            float segHSSum = 0f, segSCSum = 0f, segCNSum = 0f, segArchMin = float.PositiveInfinity, segArchMax = float.NegativeInfinity;

            PlayableGraph graph = PlayableGraph.Create("PolishDiagGraph");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var playable = AnimationClipPlayable.Create(graph, clip);
                var output = AnimationPlayableOutput.Create(graph, "Anim", animator);
                output.SetSourcePlayable(playable);
                graph.Play();

                for (int f = 0; f < n; f++)
                {
                    playable.SetTime((float)f / fps);
                    graph.Evaluate(0f);

                    hipsPos[f] = hips != null ? hips.position : Vector3.zero;
                    chestPos[f] = chest != null ? chest.position : Vector3.zero;
                    headPos[f] = head != null ? head.position : Vector3.zero;
                    lHandPos[f] = lHand != null ? lHand.position : Vector3.zero;
                    rHandPos[f] = rHand != null ? rHand.position : Vector3.zero;
                    headRot[f] = head != null ? head.rotation : Quaternion.identity;
                    chestRot[f] = chest != null ? chest.rotation : Quaternion.identity;
                    lHipPos[f] = lUpperLeg != null ? lUpperLeg.position : Vector3.zero;
                    rHipPos[f] = rUpperLeg != null ? rUpperLeg.position : Vector3.zero;
                    lKneePos[f] = lKnee != null ? lKnee.position : Vector3.zero;
                    rKneePos[f] = rKnee != null ? rKnee.position : Vector3.zero;
                    lFootPos[f] = lFoot != null ? lFoot.position : Vector3.zero;
                    rFootPos[f] = rFoot != null ? rFoot.position : Vector3.zero;
                    lToesPos[f] = lToes != null ? lToes.position : Vector3.zero;
                    rToesPos[f] = rToes != null ? rToes.position : Vector3.zero;

                    hipsMinY = Mathf.Min(hipsMinY, hipsPos[f].y); hipsMaxY = Mathf.Max(hipsMaxY, hipsPos[f].y);
                    hipsMinZ = Mathf.Min(hipsMinZ, hipsPos[f].z); hipsMaxZ = Mathf.Max(hipsMaxZ, hipsPos[f].z);
                    chestMinY = Mathf.Min(chestMinY, chestPos[f].y); chestMaxY = Mathf.Max(chestMaxY, chestPos[f].y);
                    headMinY = Mathf.Min(headMinY, headPos[f].y); headMaxY = Mathf.Max(headMaxY, headPos[f].y);

                    if (lKnee != null) minKneeY = Mathf.Min(minKneeY, lKnee.position.y);
                    if (rKnee != null) minKneeY = Mathf.Min(minKneeY, rKnee.position.y);
                    if (lFoot != null) minFootY = Mathf.Min(minFootY, lFoot.position.y);
                    if (rFoot != null) minFootY = Mathf.Min(minFootY, rFoot.position.y);
                    minHandY = Mathf.Min(minHandY, Mathf.Min(lHandPos[f].y, rHandPos[f].y));
                    maxHandY = Mathf.Max(maxHandY, Mathf.Max(lHandPos[f].y, rHandPos[f].y));

                    if (lUpperArm != null && lHand != null && armFullLen > 1e-4f)
                        maxArmReach = Mathf.Max(maxArmReach, Vector3.Distance(lUpperArm.position, lHand.position) / armFullLen);
                    if (rUpperArm != null && rHand != null && rArmFullLen > 1e-4f)
                        maxArmReach = Mathf.Max(maxArmReach, Vector3.Distance(rUpperArm.position, rHand.position) / rArmFullLen);

                    if (lUpperArm != null && rUpperArm != null)
                    {
                        float sy = 0.5f * (lUpperArm.position.y + rUpperArm.position.y);
                        shoulderMinY = Mathf.Min(shoulderMinY, sy);
                        shoulderMaxY = Mathf.Max(shoulderMaxY, sy);
                        shoulderYSum += sy;
                    }
                    if (hips != null && spine != null && chest != null && neck != null)
                    {
                        Vector3 dHS = spine.position - hips.position;
                        Vector3 dSC = chest.position - spine.position;
                        Vector3 dCN = neck.position - chest.position;
                        float pHS = Mathf.Atan2(dHS.z, dHS.y) * Mathf.Rad2Deg;
                        float pSC = Mathf.Atan2(dSC.z, dSC.y) * Mathf.Rad2Deg;
                        float pCN = Mathf.Atan2(dCN.z, dCN.y) * Mathf.Rad2Deg;
                        float sArch = pHS - pCN;
                        segHSSum += pHS; segSCSum += pSC; segCNSum += pCN;
                        segArchMin = Mathf.Min(segArchMin, sArch);
                        segArchMax = Mathf.Max(segArchMax, sArch);
                    }

                    // Sagittal pitch from vertical (+Y -> +Z = +90 deg = horizontal forward; >90 = nose-down below horizontal)
                    Vector3 hUp = hips != null ? (hips.rotation * hipsLocalUp).normalized : Vector3.up;
                    Vector3 sUp = spine != null ? (spine.rotation * spineLocalUp).normalized : Vector3.up;
                    Vector3 cUp = chest != null ? (chest.rotation * chestLocalUp).normalized : Vector3.up;
                    float hPitch = Mathf.Atan2(hUp.z, hUp.y) * Mathf.Rad2Deg;
                    float sPitch = Mathf.Atan2(sUp.z, sUp.y) * Mathf.Rad2Deg;
                    float cPitch = Mathf.Atan2(cUp.z, cUp.y) * Mathf.Rad2Deg;
                    // Lumbar arch: positive when Chest tilts MORE upward (smaller pitch from vertical) than Hips (swayback/arched back)
                    float arch = hPitch - cPitch;

                    hipsPitchSum += hPitch;
                    spinePitchSum += sPitch;
                    chestPitchSum += cPitch;
                    lumbarArchSum += arch;
                    lumbarArchMin = Mathf.Min(lumbarArchMin, arch);
                    lumbarArchMax = Mathf.Max(lumbarArchMax, arch);

                    // Head world gaze (relative to +Z forward, +Y up)
                    Vector3 gFwd = head != null ? (head.rotation * headLocalFwd).normalized : Vector3.forward;
                    Vector3 gRight = head != null ? (head.rotation * headLocalRight).normalized : Vector3.right;
                    float gPitch = Mathf.Asin(Mathf.Clamp(gFwd.y, -1f, 1f)) * Mathf.Rad2Deg; // + = looking up, - = looking down
                    float gYaw = Mathf.Atan2(gFwd.x, gFwd.z) * Mathf.Rad2Deg;                 // + = looking right, - = looking left
                    float gRoll = Mathf.Asin(Mathf.Clamp(gRight.y, -1f, 1f)) * Mathf.Rad2Deg;
                    headPitchSum += gPitch;
                    headPitchMin = Mathf.Min(headPitchMin, gPitch);
                    headPitchMax = Mathf.Max(headPitchMax, gPitch);
                    headYawSum += gYaw;
                    headYawAbsMax = Mathf.Max(headYawAbsMax, Mathf.Abs(gYaw));
                    headRollAbsMax = Mathf.Max(headRollAbsMax, Mathf.Abs(gRoll));
                }
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
                animator.enabled = prevEnabled;
                animator.applyRootMotion = prevRootMotion;
                animator.cullingMode = prevCulling;
            }

            float hipsJerkMm = ComputePosJerkRmsMm(hipsPos);
            float chestJerkMm = ComputePosJerkRmsMm(chestPos);
            float headJerkMm = ComputePosJerkRmsMm(headPos);
            float handJerkMm = 0.5f * (ComputePosJerkRmsMm(lHandPos) + ComputePosJerkRmsMm(rHandPos));
            float headRotJerkDeg = ComputeRotJerkRmsDeg(headRot);
            float chestRotJerkDeg = ComputeRotJerkRmsDeg(chestRot);
            float loopSeamMm = Vector3.Distance(hipsPos[0], hipsPos[n - 1]) * 1000f;

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "POLISH_DIAG[{0}]: Clip={1} Frames={2} Mats={3}/{4} Err={5} | PitchFromVert(Hips={6:F1} Spine={7:F1} Chest={8:F1}) LowerLumbar={24:F1}deg TotalArch={9:F1}deg[{10:F1},{11:F1}] | Y(Hips=[{12:F3},{13:F3}] Chest=[{14:F3},{15:F3}] Head=[{16:F3},{17:F3}]) HipsZSpan={18:F3}m | Ground(Knee={19:F3} Hand=[{20:F3},{21:F3}] Foot={22:F3}) ArmReachMax={23:F3}",
                tag, clip.name, n, matsWithTex, totalMats, errShaders,
                hipsPitchSum / n, spinePitchSum / n, chestPitchSum / n,
                lumbarArchSum / n, lumbarArchMin, lumbarArchMax,
                hipsMinY, hipsMaxY, chestMinY, chestMaxY, headMinY, headMaxY,
                hipsMaxZ - hipsMinZ, minKneeY, minHandY, maxHandY, minFootY, maxArmReach,
                (hipsPitchSum - spinePitchSum) / n));

            float headSpanXMm = 0f, headSpanYMm = (headMaxY - headMinY) * 1000f, headSpanZMm = 0f;
            {
                float hMinX = float.MaxValue, hMaxX = float.MinValue, hMinZ = float.MaxValue, hMaxZ = float.MinValue;
                for (int i = 0; i < n; i++)
                {
                    if (headPos[i].x < hMinX) hMinX = headPos[i].x;
                    if (headPos[i].x > hMaxX) hMaxX = headPos[i].x;
                    if (headPos[i].z < hMinZ) hMinZ = headPos[i].z;
                    if (headPos[i].z > hMaxZ) hMaxZ = headPos[i].z;
                }
                headSpanXMm = (hMaxX - hMinX) * 1000f;
                headSpanZMm = (hMaxZ - hMinZ) * 1000f;
            }
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "POLISH_GAZE_JERK[{0}]: HeadPitch={1:+0.0;-0.0}deg[{2:+0.0;-0.0},{3:+0.0;-0.0}] HeadYawAvg={4:+0.0;-0.0}deg(MaxAbs={5:F1}) HeadRollMaxAbs={6:F1}deg HeadPosSpan=({14:F1},{15:F1},{16:F1})mm | JerkRMS_mm(Hips={7:F2} Chest={8:F2} Head={9:F2} Hand={10:F2}) RotJerkRMS_deg(Chest={11:F2} Head={12:F2}) LoopSeam={13:F2}mm",
                tag, headPitchSum / n, headPitchMin, headPitchMax, headYawSum / n, headYawAbsMax, headRollAbsMax,
                hipsJerkMm, chestJerkMm, headJerkMm, handJerkMm, chestRotJerkDeg, headRotJerkDeg, loopSeamMm,
                headSpanXMm, headSpanYMm, headSpanZMm));

            // Lower-body 3D geometry report (mean & Z-range)
            Vector3 mHips = Mean(hipsPos), mLKnee = Mean(lKneePos), mRKnee = Mean(rKneePos);
            Vector3 mLFoot = Mean(lFootPos), mRFoot = Mean(rFootPos), mLToes = Mean(lToesPos), mRToes = Mean(rToesPos);
            float lKneeYMin = MinY(lKneePos), lKneeYMax = MaxY(lKneePos), lKneeZSpan = SpanZ(lKneePos);
            float rKneeYMin = MinY(rKneePos), rKneeYMax = MaxY(rKneePos), rKneeZSpan = SpanZ(rKneePos);
            float lFootYMin = MinY(lFootPos), lFootYMax = MaxY(lFootPos);
            float rFootYMin = MinY(rFootPos), rFootYMax = MaxY(rFootPos);
            float kneeBendL = Vector3.Angle(mLKnee - Mean(lHipPos), mLFoot - mLKnee);
            float kneeBendR = Vector3.Angle(mRKnee - Mean(rHipPos), mRFoot - mRKnee);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "POLISH_LOWER_BODY[{0}]: ThighLen={1:F3} ShinLen={2:F3} | MeanHips=({3:F3},{4:F3},{5:F3}) | LKnee=({6:F3},{7:F3},{8:F3}) Y=[{9:F3},{10:F3}] ZSpan={11:F3} | RKnee=({12:F3},{13:F3},{14:F3}) Y=[{15:F3},{16:F3}] ZSpan={17:F3} | LFoot=({18:F3},{19:F3},{20:F3}) Y=[{21:F3},{22:F3}] | RFoot=({23:F3},{24:F3},{25:F3}) Y=[{26:F3},{27:F3}] | LToesY={28:F3} RToesY={29:F3} | KneeFlexDeg(L={30:F1},R={31:F1})",
                tag, thighLen, shinLen, mHips.x, mHips.y, mHips.z,
                mLKnee.x, mLKnee.y, mLKnee.z, lKneeYMin, lKneeYMax, lKneeZSpan,
                mRKnee.x, mRKnee.y, mRKnee.z, rKneeYMin, rKneeYMax, rKneeZSpan,
                mLFoot.x, mLFoot.y, mLFoot.z, lFootYMin, lFootYMax,
                mRFoot.x, mRFoot.y, mRFoot.z, rFootYMin, rFootYMax,
                mLToes.y, mRToes.y, kneeBendL, kneeBendR));

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "POLISH_BACK_PROFILE[{0}]: ShoulderY=[{1:F3},{2:F3}](avg={3:F3}) | SegPitch(Hips->Spine={4:F1} Spine->Chest={5:F1} Chest->Neck={6:F1}) SegBackArch={7:+0.0;-0.0}deg[{8:+0.0;-0.0},{9:+0.0;-0.0}]",
                tag, shoulderMinY, shoulderMaxY, shoulderYSum / n,
                segHSSum / n, segSCSum / n, segCNSum / n,
                (segHSSum - segCNSum) / n, segArchMin, segArchMax));

            string armReachStr = maxArmReach.ToString("F3", CultureInfo.InvariantCulture);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "RESULT_JSON:{{\"tag\":\"{0}\",\"clip\":\"{1}\",\"frames\":{2},\"mats_with_tex\":{3},\"mats_total\":{4},\"err_shaders\":{5},\"hips_pitch_deg\":{6:F1},\"spine_pitch_deg\":{20:F1},\"chest_pitch_deg\":{7:F1},\"lower_lumbar_deg\":{21:F1},\"total_arch_deg\":{8:F1},\"chest_y_avg\":{9:F4},\"head_pitch_deg\":{10:F1},\"head_yaw_max_deg\":{11:F1},\"head_roll_max_deg\":{12:F1},\"chest_jerk_mm\":{13:F3},\"head_jerk_mm\":{14:F3},\"hand_jerk_mm\":{15:F3},\"head_rot_jerk_deg\":{16:F3},\"min_knee_y\":{17:F4},\"min_hand_y\":{18:F4},\"arm_reach_max\":{19}}}",
                tag, clip.name, n, matsWithTex, totalMats, errShaders,
                hipsPitchSum / n, chestPitchSum / n, lumbarArchSum / n,
                0.5f * (chestMinY + chestMaxY), headPitchSum / n, headYawAbsMax, headRollAbsMax,
                chestJerkMm, headJerkMm, handJerkMm, headRotJerkDeg, minKneeY, minHandY, armReachStr,
                spinePitchSum / n, (hipsPitchSum - spinePitchSum) / n));
        }

        private static Quaternion CaptureRestBoneBasis(Transform bone, Transform child, Vector3 worldRight)
        {
            if (bone == null || child == null) return Quaternion.identity;
            Vector3 wDown = (child.position - bone.position).normalized;
            Vector3 wFwd = Vector3.Cross(wDown, worldRight);
            if (wFwd.sqrMagnitude < 1e-5f) wFwd = Vector3.forward;
            wFwd.Normalize();
            Vector3 localDown = bone.InverseTransformDirection(wDown).normalized;
            Vector3 localFwd = bone.InverseTransformDirection(wFwd).normalized;
            Quaternion qRest = Quaternion.LookRotation(localFwd, -localDown);
            return Quaternion.Inverse(qRest);
        }

        private static Quaternion CaptureRestFootBasis(Transform foot, Transform toes, Vector3 worldRight)
        {
            if (foot == null) return Quaternion.identity;
            Vector3 wFwd = toes != null ? (toes.position - foot.position).normalized : Vector3.forward;
            Vector3 wUp = Vector3.Cross(wFwd, worldRight);
            if (wUp.sqrMagnitude < 1e-5f) wUp = Vector3.up;
            wUp.Normalize();
            Vector3 localFwd = foot.InverseTransformDirection(wFwd).normalized;
            Vector3 localUp = foot.InverseTransformDirection(wUp).normalized;
            Quaternion qRest = Quaternion.LookRotation(localFwd, localUp);
            return Quaternion.Inverse(qRest);
        }

        private static void SolveKneelingFixedLeg(
            Transform upperLeg,
            Transform knee,
            Transform foot,
            Quaternion invRestUpperLeg,
            Quaternion invRestLowerLeg,
            Quaternion invRestFoot,
            Vector3 kneeTarget,
            float footTargetY,
            float footTargetX,
            float shinLen)
        {
            // 1) Orient UpperLeg directly from hip socket to fixed floor knee with zero twist
            Vector3 tDown = (kneeTarget - upperLeg.position).normalized;
            Vector3 tFwd = Vector3.Cross(tDown, Vector3.right);
            if (tFwd.sqrMagnitude < 1e-5f) tFwd = Vector3.forward;
            tFwd.Normalize();
            upperLeg.rotation = Quaternion.LookRotation(tFwd, -tDown) * invRestUpperLeg;

            // 2) Orient LowerLeg (shin) from actual knee position straight back along floor to footTarget
            Vector3 kPos = knee.position;
            float dy = Mathf.Clamp(footTargetY - kPos.y, -shinLen * 0.85f, shinLen * 0.85f);
            float dx = Mathf.Clamp(footTargetX - kPos.x, -shinLen * 0.5f, shinLen * 0.5f);
            float dz = -Mathf.Sqrt(Mathf.Max(1e-5f, shinLen * shinLen - dy * dy - dx * dx));
            Vector3 footTarget = new Vector3(kPos.x + dx, kPos.y + dy, kPos.z + dz);

            Vector3 sDown = (footTarget - kPos).normalized;
            Vector3 sFwd = Vector3.Cross(sDown, Vector3.right);
            if (sFwd.sqrMagnitude < 1e-5f) sFwd = Vector3.down;
            sFwd.Normalize();
            knee.rotation = Quaternion.LookRotation(sFwd, -sDown) * invRestLowerLeg;

            // 3) Relax ankle (plantarflexed smoothly so instep rests toward floor, sole faces up)
            Vector3 fFwd = new Vector3(0f, -0.22f, -0.975f).normalized;
            Vector3 fUp = Vector3.Cross(fFwd, Vector3.right).normalized;
            foot.rotation = Quaternion.LookRotation(fFwd, fUp) * invRestFoot;
        }

        private static void SettleShinToFloorHeight(Transform knee, Transform foot, float targetFootY)
        {
            Vector3 kPos = knee.position;
            Vector3 curShin = foot.position - kPos;
            float shinLen = curShin.magnitude;
            if (shinLen < 0.05f) return;

            float desiredDy = Mathf.Clamp(targetFootY - kPos.y, -shinLen * 0.85f, shinLen * 0.85f);
            float horizSq = Mathf.Max(1e-5f, shinLen * shinLen - desiredDy * desiredDy);
            Vector2 horiz = new Vector2(curShin.x, curShin.z);
            if (horiz.sqrMagnitude < 1e-5f) horiz = new Vector2(0f, -1f);
            horiz = horiz.normalized * Mathf.Sqrt(horizSq);
            Vector3 targetShin = new Vector3(horiz.x, desiredDy, horiz.y);

            Quaternion qDelta = Quaternion.FromToRotation(curShin.normalized, targetShin.normalized);
            knee.rotation = qDelta * knee.rotation;
        }

        private static void SyncFootIKGoalsClosedLoop(
            Animator animator,
            HumanPoseHandler handler,
            AnimationClip srcClip,
            AnimationClip outClip,
            int numFrames,
            float fps,
            Transform lKnee,
            Transform rKnee,
            Transform lFoot,
            Transform rFoot)
        {
            float dt = 1f / fps;
            float hScale = Mathf.Max(0.1f, animator.humanScale);

            // 1) Capture exact target FK foot positions/rotations and bodyRotation on outClip (FootIK = false)
            var fkLPos = new Vector3[numFrames];
            var fkRPos = new Vector3[numFrames];
            var fkLRot = new Quaternion[numFrames];
            var fkRRot = new Quaternion[numFrames];
            var fkLKneePos = new Vector3[numFrames];
            var fkRKneePos = new Vector3[numFrames];
            var bodyRot = new Quaternion[numFrames];

            var fkGraph = PlayableGraph.Create("PolishSyncFootFK");
            try
            {
                fkGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var fkOut = AnimationPlayableOutput.Create(fkGraph, "Anim", animator);
                var fkPlay = AnimationClipPlayable.Create(fkGraph, outClip);
                fkPlay.SetApplyFootIK(false);
                fkPlay.SetApplyPlayableIK(false);
                fkOut.SetSourcePlayable(fkPlay);
                fkGraph.Play();

                var hp = new HumanPose();
                for (int f = 0; f < numFrames; f++)
                {
                    fkPlay.SetTime(f * dt);
                    fkGraph.Evaluate(0f);
                    fkLPos[f] = lFoot.position;
                    fkRPos[f] = rFoot.position;
                    fkLRot[f] = lFoot.rotation;
                    fkRRot[f] = rFoot.rotation;
                    fkLKneePos[f] = lKnee != null ? lKnee.position : Vector3.zero;
                    fkRKneePos[f] = rKnee != null ? rKnee.position : Vector3.zero;
                    handler.GetHumanPose(ref hp);
                    bodyRot[f] = hp.bodyRotation;
                }
            }
            finally
            {
                if (fkGraph.IsValid()) fkGraph.Destroy();
            }

            // 2) Initialize LeftFootT/Q and RightFootT/Q from srcClip if present, else identity/zero
            var tL = new Vector3[numFrames];
            var tR = new Vector3[numFrames];
            var qL = new Quaternion[numFrames];
            var qR = new Quaternion[numFrames];

            var cSrcLTx = GetAnimatorCurve(srcClip, "LeftFootT.x");
            var cSrcLTy = GetAnimatorCurve(srcClip, "LeftFootT.y");
            var cSrcLTz = GetAnimatorCurve(srcClip, "LeftFootT.z");
            var cSrcRTx = GetAnimatorCurve(srcClip, "RightFootT.x");
            var cSrcRTy = GetAnimatorCurve(srcClip, "RightFootT.y");
            var cSrcRTz = GetAnimatorCurve(srcClip, "RightFootT.z");
            var cSrcLQx = GetAnimatorCurve(srcClip, "LeftFootQ.x");
            var cSrcLQy = GetAnimatorCurve(srcClip, "LeftFootQ.y");
            var cSrcLQz = GetAnimatorCurve(srcClip, "LeftFootQ.z");
            var cSrcLQw = GetAnimatorCurve(srcClip, "LeftFootQ.w");
            var cSrcRQx = GetAnimatorCurve(srcClip, "RightFootQ.x");
            var cSrcRQy = GetAnimatorCurve(srcClip, "RightFootQ.y");
            var cSrcRQz = GetAnimatorCurve(srcClip, "RightFootQ.z");
            var cSrcRQw = GetAnimatorCurve(srcClip, "RightFootQ.w");

            for (int f = 0; f < numFrames; f++)
            {
                float t = f * dt;
                tL[f] = (cSrcLTx != null && cSrcLTy != null && cSrcLTz != null)
                    ? new Vector3(cSrcLTx.Evaluate(t), cSrcLTy.Evaluate(t), cSrcLTz.Evaluate(t))
                    : Vector3.zero;
                tR[f] = (cSrcRTx != null && cSrcRTy != null && cSrcRTz != null)
                    ? new Vector3(cSrcRTx.Evaluate(t), cSrcRTy.Evaluate(t), cSrcRTz.Evaluate(t))
                    : Vector3.zero;
                qL[f] = (cSrcLQx != null && cSrcLQy != null && cSrcLQz != null && cSrcLQw != null)
                    ? new Quaternion(cSrcLQx.Evaluate(t), cSrcLQy.Evaluate(t), cSrcLQz.Evaluate(t), cSrcLQw.Evaluate(t)).normalized
                    : Quaternion.identity;
                qR[f] = (cSrcRQx != null && cSrcRQy != null && cSrcRQz != null && cSrcRQw != null)
                    ? new Quaternion(cSrcRQx.Evaluate(t), cSrcRQy.Evaluate(t), cSrcRQz.Evaluate(t), cSrcRQw.Evaluate(t)).normalized
                    : Quaternion.identity;
            }

            // 3) Closed-loop iterative convergence (5 iterations) so FootIK=true matches FK to < 1mm & < 0.2 deg
            float finalFootPosErrMm = 0f, finalKneePosErrMm = 0f, finalFootRotErrDeg = 0f;
            for (int iter = 0; iter < 5; iter++)
            {
                WriteFootIKCurves(outClip, numFrames, fps, tL, tR, qL, qR);

                float maxFootPosErr = 0f, maxKneePosErr = 0f, maxFootRotErr = 0f;
                var ikGraph = PlayableGraph.Create("PolishSyncFootIK");
                try
                {
                    ikGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var ikOut = AnimationPlayableOutput.Create(ikGraph, "Anim", animator);
                    var ikPlay = AnimationClipPlayable.Create(ikGraph, outClip);
                    ikPlay.SetApplyFootIK(true);
                    ikPlay.SetApplyPlayableIK(false);
                    ikOut.SetSourcePlayable(ikPlay);
                    ikGraph.Play();

                    for (int f = 0; f < numFrames; f++)
                    {
                        ikPlay.SetTime(f * dt);
                        ikGraph.Evaluate(0f);

                        float errPosL = Vector3.Distance(fkLPos[f], lFoot.position);
                        float errPosR = Vector3.Distance(fkRPos[f], rFoot.position);
                        float errRotL = Quaternion.Angle(fkLRot[f], lFoot.rotation);
                        float errRotR = Quaternion.Angle(fkRRot[f], rFoot.rotation);
                        maxFootPosErr = Mathf.Max(maxFootPosErr, Mathf.Max(errPosL, errPosR));
                        maxFootRotErr = Mathf.Max(maxFootRotErr, Mathf.Max(errRotL, errRotR));
                        if (lKnee != null) maxKneePosErr = Mathf.Max(maxKneePosErr, Vector3.Distance(fkLKneePos[f], lKnee.position));
                        if (rKnee != null) maxKneePosErr = Mathf.Max(maxKneePosErr, Vector3.Distance(fkRKneePos[f], rKnee.position));

                        Quaternion invB = Quaternion.Inverse(bodyRot[f]);
                        tL[f] += invB * (fkLPos[f] - lFoot.position) / hScale;
                        tR[f] += invB * (fkRPos[f] - rFoot.position) / hScale;

                        Quaternion dWorldL = fkLRot[f] * Quaternion.Inverse(lFoot.rotation);
                        Quaternion dWorldR = fkRRot[f] * Quaternion.Inverse(rFoot.rotation);
                        qL[f] = ((invB * dWorldL * bodyRot[f]) * qL[f]).normalized;
                        qR[f] = ((invB * dWorldR * bodyRot[f]) * qR[f]).normalized;
                    }
                }
                finally
                {
                    if (ikGraph.IsValid()) ikGraph.Destroy();
                }

                finalFootPosErrMm = maxFootPosErr * 1000f;
                finalKneePosErrMm = maxKneePosErr * 1000f;
                finalFootRotErrDeg = maxFootRotErr;
            }

            // Final write after last correction + final verification pass
            WriteFootIKCurves(outClip, numFrames, fps, tL, tR, qL, qR);
            {
                float maxFootPosErr = 0f, maxKneePosErr = 0f, maxFootRotErr = 0f;
                var vGraph = PlayableGraph.Create("PolishSyncFootVerify");
                try
                {
                    vGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var vOut = AnimationPlayableOutput.Create(vGraph, "Anim", animator);
                    var vPlay = AnimationClipPlayable.Create(vGraph, outClip);
                    vPlay.SetApplyFootIK(true);
                    vPlay.SetApplyPlayableIK(false);
                    vOut.SetSourcePlayable(vPlay);
                    vGraph.Play();

                    for (int f = 0; f < numFrames; f++)
                    {
                        vPlay.SetTime(f * dt);
                        vGraph.Evaluate(0f);
                        maxFootPosErr = Mathf.Max(maxFootPosErr, Mathf.Max(Vector3.Distance(fkLPos[f], lFoot.position), Vector3.Distance(fkRPos[f], rFoot.position)));
                        maxFootRotErr = Mathf.Max(maxFootRotErr, Mathf.Max(Quaternion.Angle(fkLRot[f], lFoot.rotation), Quaternion.Angle(fkRRot[f], rFoot.rotation)));
                        if (lKnee != null) maxKneePosErr = Mathf.Max(maxKneePosErr, Vector3.Distance(fkLKneePos[f], lKnee.position));
                        if (rKnee != null) maxKneePosErr = Mathf.Max(maxKneePosErr, Vector3.Distance(fkRKneePos[f], rKnee.position));
                    }
                }
                finally
                {
                    if (vGraph.IsValid()) vGraph.Destroy();
                }
                finalFootPosErrMm = maxFootPosErr * 1000f;
                finalKneePosErrMm = maxKneePosErr * 1000f;
                finalFootRotErrDeg = maxFootRotErr;
            }

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "POLISH_FOOTIK_SYNC: Converged FootPosErrMax={0:F2}mm KneePosErrMax={1:F2}mm FootRotErrMax={2:F2}deg",
                finalFootPosErrMm, finalKneePosErrMm, finalFootRotErrDeg));
        }

        private static void WriteFootIKCurves(
            AnimationClip clip,
            int numFrames,
            float fps,
            Vector3[] tL,
            Vector3[] tR,
            Quaternion[] qL,
            Quaternion[] qR)
        {
            var qLCont = new Quaternion[numFrames + 1];
            var qRCont = new Quaternion[numFrames + 1];
            for (int f = 0; f < numFrames; f++)
            {
                qLCont[f] = qL[f];
                qRCont[f] = qR[f];
                if (f > 0 && Quaternion.Dot(qLCont[f], qLCont[f - 1]) < 0f) qLCont[f] = Negate(qLCont[f]);
                if (f > 0 && Quaternion.Dot(qRCont[f], qRCont[f - 1]) < 0f) qRCont[f] = Negate(qRCont[f]);
            }
            qLCont[numFrames] = Quaternion.Dot(qLCont[0], qLCont[numFrames - 1]) < 0f ? Negate(qLCont[0]) : qLCont[0];
            qRCont[numFrames] = Quaternion.Dot(qRCont[0], qRCont[numFrames - 1]) < 0f ? Negate(qRCont[0]) : qRCont[0];

            SetPeriodicCurve(clip, "LeftFootT.x", numFrames, fps, f => tL[f % numFrames].x);
            SetPeriodicCurve(clip, "LeftFootT.y", numFrames, fps, f => tL[f % numFrames].y);
            SetPeriodicCurve(clip, "LeftFootT.z", numFrames, fps, f => tL[f % numFrames].z);
            SetPeriodicCurve(clip, "RightFootT.x", numFrames, fps, f => tR[f % numFrames].x);
            SetPeriodicCurve(clip, "RightFootT.y", numFrames, fps, f => tR[f % numFrames].y);
            SetPeriodicCurve(clip, "RightFootT.z", numFrames, fps, f => tR[f % numFrames].z);

            SetPeriodicCurve(clip, "LeftFootQ.x", numFrames, fps, f => qLCont[f].x);
            SetPeriodicCurve(clip, "LeftFootQ.y", numFrames, fps, f => qLCont[f].y);
            SetPeriodicCurve(clip, "LeftFootQ.z", numFrames, fps, f => qLCont[f].z);
            SetPeriodicCurve(clip, "LeftFootQ.w", numFrames, fps, f => qLCont[f].w);
            SetPeriodicCurve(clip, "RightFootQ.x", numFrames, fps, f => qRCont[f].x);
            SetPeriodicCurve(clip, "RightFootQ.y", numFrames, fps, f => qRCont[f].y);
            SetPeriodicCurve(clip, "RightFootQ.z", numFrames, fps, f => qRCont[f].z);
            SetPeriodicCurve(clip, "RightFootQ.w", numFrames, fps, f => qRCont[f].w);
        }

        private static AnimationCurve GetAnimatorCurve(AnimationClip clip, string propName)
        {
            var binding = EditorCurveBinding.FloatCurve("", typeof(Animator), propName);
            return AnimationUtility.GetEditorCurve(clip, binding);
        }

        private static float SolveTwoBoneArmIK(
            Transform upperArm,
            Transform lowerArm,
            Transform hand,
            Vector3 targetHandPos,
            Vector3 poleOffset,
            Quaternion targetHandRot,
            float len1,
            float len2,
            float maxReachRatio)
        {
            Vector3 shoulderPos = upperArm.position;
            Vector3 toTarget = targetHandPos - shoulderPos;
            float dist = toTarget.magnitude;
            float maxLen = (len1 + len2) * Mathf.Clamp(maxReachRatio, 0.70f, 0.995f);
            float minLen = Mathf.Max(0.05f, Mathf.Abs(len1 - len2) + 0.02f);
            float reachRatio = dist / Mathf.Max(1e-4f, len1 + len2);
            if (dist < 1e-5f) return 0f;

            Vector3 dir = toTarget / dist;
            float clampedDist = Mathf.Clamp(dist, minLen, maxLen);
            Vector3 clampedTarget = shoulderPos + dir * clampedDist;

            // Law of cosines for elbow position
            float cosA = Mathf.Clamp((len1 * len1 + clampedDist * clampedDist - len2 * len2) / (2f * len1 * clampedDist), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));

            // Orthogonalize pole direction against dir
            Vector3 poleDir = poleOffset - Vector3.Dot(poleOffset, dir) * dir;
            if (poleDir.sqrMagnitude < 1e-6f)
                poleDir = Vector3.Cross(dir, Vector3.up);
            if (poleDir.sqrMagnitude < 1e-6f)
                poleDir = Vector3.right;
            poleDir.Normalize();

            Vector3 desiredElbow = shoulderPos + dir * (len1 * cosA) + poleDir * (len1 * sinA);

            // Rotate UpperArm so LowerArm lands on desiredElbow (preserve twist around bone axis via swing rotation)
            Vector3 curUpperDir = (lowerArm.position - shoulderPos).normalized;
            Vector3 newUpperDir = (desiredElbow - shoulderPos).normalized;
            if (curUpperDir.sqrMagnitude > 1e-6f && newUpperDir.sqrMagnitude > 1e-6f)
            {
                Quaternion qUpper = Quaternion.FromToRotation(curUpperDir, newUpperDir);
                upperArm.rotation = qUpper * upperArm.rotation;
            }

            // Rotate LowerArm so Hand lands on clampedTarget
            Vector3 elbowPosNow = lowerArm.position;
            Vector3 curLowerDir = (hand.position - elbowPosNow).normalized;
            Vector3 newLowerDir = (clampedTarget - elbowPosNow).normalized;
            if (curLowerDir.sqrMagnitude > 1e-6f && newLowerDir.sqrMagnitude > 1e-6f)
            {
                Quaternion qLower = Quaternion.FromToRotation(curLowerDir, newLowerDir);
                lowerArm.rotation = qLower * lowerArm.rotation;
            }

            // Keep smoothed wrist orientation
            hand.rotation = targetHandRot;
            return reachRatio;
        }

        private static HumanPose BuildHumanPose(Vector3 pos, Quaternion rot, float[][] muscles, int f, int muscleCount)
        {
            var m = new float[muscleCount];
            for (int i = 0; i < muscleCount; i++) m[i] = muscles[i][f];
            return new HumanPose { bodyPosition = pos, bodyRotation = rot, muscles = m };
        }

        private static void SetPeriodicCurve(AnimationClip clip, string propName, int numFrames, float fps, Func<int, float> valueAt)
        {
            var keys = new Keyframe[numFrames + 1];
            float dt = 1f / fps;
            for (int f = 0; f <= numFrames; f++)
            {
                float vPrev = valueAt((f - 1 + numFrames) % numFrames);
                float vCurr = valueAt(f % numFrames);
                float vNext = valueAt((f + 1) % numFrames);
                float slope = (vNext - vPrev) / (2f * dt);
                keys[f] = new Keyframe(f * dt, vCurr, slope, slope);
            }
            var curve = new AnimationCurve(keys);
            clip.SetCurve("", typeof(Animator), propName, curve);
        }

        private static float[] SmoothPeriodicFloat(float[] src, float sigma)
        {
            int n = src.Length;
            int radius = Mathf.Max(1, Mathf.CeilToInt(sigma * 3f));
            var weights = BuildGaussianKernel(radius, sigma);
            var dst = new float[n];
            for (int i = 0; i < n; i++)
            {
                float acc = 0f;
                for (int k = -radius; k <= radius; k++)
                    acc += src[(i + k % n + n) % n] * weights[k + radius];
                dst[i] = acc;
            }
            return dst;
        }

        private static Vector3[] SmoothPeriodicVec3(Vector3[] src, float sigma)
        {
            int n = src.Length;
            int radius = Mathf.Max(1, Mathf.CeilToInt(sigma * 3f));
            var weights = BuildGaussianKernel(radius, sigma);
            var dst = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 acc = Vector3.zero;
                for (int k = -radius; k <= radius; k++)
                    acc += src[(i + k % n + n) % n] * weights[k + radius];
                dst[i] = acc;
            }
            return dst;
        }

        private static Quaternion[] SmoothPeriodicQuat(Quaternion[] src, float sigma)
        {
            int n = src.Length;
            int radius = Mathf.Max(1, Mathf.CeilToInt(sigma * 3f));
            var weights = BuildGaussianKernel(radius, sigma);
            var dst = new Quaternion[n];
            for (int i = 0; i < n; i++)
            {
                float x = 0f, y = 0f, z = 0f, w = 0f;
                Quaternion refQ = src[i];
                for (int k = -radius; k <= radius; k++)
                {
                    Quaternion q = src[(i + k % n + n) % n];
                    if (Quaternion.Dot(q, refQ) < 0f) q = Negate(q);
                    float wt = weights[k + radius];
                    x += q.x * wt; y += q.y * wt; z += q.z * wt; w += q.w * wt;
                }
                float mag = Mathf.Sqrt(x * x + y * y + z * z + w * w);
                dst[i] = mag > 1e-6f ? new Quaternion(x / mag, y / mag, z / mag, w / mag) : refQ;
            }
            return dst;
        }

        private static float[] BuildGaussianKernel(int radius, float sigma)
        {
            var w = new float[2 * radius + 1];
            float sum = 0f;
            float inv2s2 = 1f / (2f * sigma * sigma);
            for (int k = -radius; k <= radius; k++)
            {
                float v = Mathf.Exp(-(k * k) * inv2s2);
                w[k + radius] = v;
                sum += v;
            }
            for (int i = 0; i < w.Length; i++) w[i] /= sum;
            return w;
        }

        private static float ComputePosJerkRmsMm(Vector3[] pts)
        {
            int n = pts.Length;
            if (n < 3) return 0f;
            double sumSq = 0.0;
            for (int i = 0; i < n; i++)
            {
                Vector3 a = pts[(i - 1 + n) % n];
                Vector3 b = pts[i];
                Vector3 c = pts[(i + 1) % n];
                Vector3 d2 = c - 2f * b + a;
                sumSq += d2.sqrMagnitude;
            }
            return (float)(Math.Sqrt(sumSq / n) * 1000.0);
        }

        private static float ComputeRotJerkRmsDeg(Quaternion[] rots)
        {
            int n = rots.Length;
            if (n < 3) return 0f;
            double sumSq = 0.0;
            for (int i = 0; i < n; i++)
            {
                Quaternion a = rots[(i - 1 + n) % n];
                Quaternion b = rots[i];
                Quaternion c = rots[(i + 1) % n];
                // Angular acceleration ≈ angle(b^-1 c, a^-1 b)
                Quaternion d1 = Quaternion.Inverse(a) * b;
                Quaternion d2 = Quaternion.Inverse(b) * c;
                float ang = Quaternion.Angle(d1, d2);
                sumSq += ang * ang;
            }
            return (float)Math.Sqrt(sumSq / n);
        }

        private static Quaternion Negate(Quaternion q) => new Quaternion(-q.x, -q.y, -q.z, -q.w);

        private static Vector3 Mean(Vector3[] arr)
        {
            Vector3 s = Vector3.zero;
            for (int i = 0; i < arr.Length; i++) s += arr[i];
            return arr.Length > 0 ? s / arr.Length : Vector3.zero;
        }
        private static float MinY(Vector3[] arr)
        {
            float m = float.PositiveInfinity;
            for (int i = 0; i < arr.Length; i++) if (arr[i].y < m) m = arr[i].y;
            return m;
        }
        private static float MaxY(Vector3[] arr)
        {
            float m = float.NegativeInfinity;
            for (int i = 0; i < arr.Length; i++) if (arr[i].y > m) m = arr[i].y;
            return m;
        }
        private static float SpanZ(Vector3[] arr)
        {
            float mn = float.PositiveInfinity, mx = float.NegativeInfinity;
            for (int i = 0; i < arr.Length; i++) { if (arr[i].z < mn) mn = arr[i].z; if (arr[i].z > mx) mx = arr[i].z; }
            return mx - mn;
        }

        private static void EnsureAssetFolder(string assetFolder)
        {
            string normalized = assetFolder.Replace("\\", "/").TrimEnd('/');
            if (AssetDatabase.IsValidFolder(normalized)) return;
            string[] parts = normalized.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        /// <summary>
        /// Non-destructively clones a Humanoid AnimationClip and remaps Left/Right Forearm Stretch
        /// (plus optional Arm Down-Up bias) while keeping lower body, spine, head, shoulders, fingers,
        /// FootIK, and loop closure bit-identical.
        ///   -lowerExtend: adds to the lower (extended, max) forearm end (positive = lowers forearm further down)
        ///   -upperOffset: adds to the upper (flexed, min) forearm end (positive = lowers upper peak slightly)
        /// </summary>
        public static void AdjustForearmRangeBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string sourceClipPath = GetArg(args, "-sourceClip", "");
                if (string.IsNullOrWhiteSpace(sourceClipPath))
                    throw new ArgumentException("Missing required argument: -sourceClip <Assets/...anim>");

                string outputFolder = GetArg(args, "-outputFolder", Path.GetDirectoryName(sourceClipPath)?.Replace("\\", "/") ?? "Assets/GameCharacters/Common/Motions/Seiza_Forearm_Derived");
                string clipName = GetArg(args, "-clipName", Path.GetFileNameWithoutExtension(sourceClipPath) + "_forearm");
                float lowerExtend = float.Parse(GetArg(args, "-lowerExtend", "0.0"), CultureInfo.InvariantCulture);
                float upperOffset = float.Parse(GetArg(args, "-upperOffset", "0.0"), CultureInfo.InvariantCulture);
                float armDownBias = float.Parse(GetArg(args, "-armDownBias", "0.0"), CultureInfo.InvariantCulture);

                var srcClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(sourceClipPath);
                if (srcClip == null) throw new FileNotFoundException($"Source AnimationClip not found: {sourceClipPath}");

                EnsureAssetFolder(outputFolder);
                string outAssetPath = $"{outputFolder.TrimEnd('/')}/{clipName}.anim";

                var outClip = new AnimationClip { name = clipName, frameRate = srcClip.frameRate };
                var bindings = AnimationUtility.GetCurveBindings(srcClip);
                float oldMin = 0f, oldMax = 0f, newMin = 0f, newMax = 0f;
                bool recordedStats = false;

                foreach (var b in bindings)
                {
                    var c = AnimationUtility.GetEditorCurve(srcClip, b);
                    if (c == null) continue;
                    var keys = c.keys;
                    var newKeys = new Keyframe[keys.Length];

                    if (b.type == typeof(Animator) && string.IsNullOrEmpty(b.path) &&
                        (b.propertyName == "Left Forearm Stretch" || b.propertyName == "Right Forearm Stretch") &&
                        keys.Length > 0)
                    {
                        float mn = float.MaxValue, mx = float.MinValue;
                        for (int i = 0; i < keys.Length; i++)
                        {
                            if (keys[i].value < mn) mn = keys[i].value;
                            if (keys[i].value > mx) mx = keys[i].value;
                        }
                        float span = Mathf.Max(1e-5f, mx - mn);
                        float scale = (span + lowerExtend - upperOffset) / span;
                        float rMin = float.MaxValue, rMax = float.MinValue;
                        for (int i = 0; i < keys.Length; i++)
                        {
                            Keyframe k = keys[i];
                            float t = Mathf.Clamp01((k.value - mn) / span); // 0=upper (flexed min), 1=lower (extended max)
                            float rawVal = k.value + upperOffset * (1f - t) + lowerExtend * t;
                            float nv = Mathf.Clamp(rawVal, -1.0f, 1.0f);
                            k.value = nv;
                            if (rawVal < -1.0f || rawVal > 1.0f)
                            {
                                k.inTangent = 0f;
                                k.outTangent = 0f;
                            }
                            else
                            {
                                k.inTangent *= scale;
                                k.outTangent *= scale;
                            }
                            newKeys[i] = k;
                            if (nv < rMin) rMin = nv;
                            if (nv > rMax) rMax = nv;
                        }
                        if (!recordedStats)
                        {
                            oldMin = mn; oldMax = mx; newMin = rMin; newMax = rMax;
                            recordedStats = true;
                        }
                        else
                        {
                            oldMin = Mathf.Min(oldMin, mn);
                            oldMax = Mathf.Max(oldMax, mx);
                            newMin = Mathf.Min(newMin, rMin);
                            newMax = Mathf.Max(newMax, rMax);
                        }
                        AnimationUtility.SetEditorCurve(outClip, b, new AnimationCurve(newKeys));
                    }
                    else if (Mathf.Abs(armDownBias) > 1e-5f && b.type == typeof(Animator) && string.IsNullOrEmpty(b.path) &&
                             (b.propertyName == "Left Arm Down-Up" || b.propertyName == "Right Arm Down-Up") &&
                             keys.Length > 0)
                    {
                        for (int i = 0; i < keys.Length; i++)
                        {
                            Keyframe k = keys[i];
                            float rawVal = k.value + armDownBias;
                            k.value = Mathf.Clamp(rawVal, -1.0f, 1.0f);
                            if (rawVal < -1.0f || rawVal > 1.0f)
                            {
                                k.inTangent = 0f;
                                k.outTangent = 0f;
                            }
                            newKeys[i] = k;
                        }
                        AnimationUtility.SetEditorCurve(outClip, b, new AnimationCurve(newKeys));
                    }
                    else
                    {
                        AnimationUtility.SetEditorCurve(outClip, b, new AnimationCurve(keys));
                    }
                }

                var settings = AnimationUtility.GetAnimationClipSettings(srcClip);
                AnimationUtility.SetAnimationClipSettings(outClip, settings);

                if (File.Exists(Path.GetFullPath(Path.Combine(Application.dataPath, "..", outAssetPath))))
                    AssetDatabase.DeleteAsset(outAssetPath);
                AssetDatabase.CreateAsset(outClip, outAssetPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "FOREARM_RANGE_DIAG: Src={0} Out={1} ForearmStretch=[{2:F3}..{3:F3}]->[{4:F3}..{5:F3}] LowerExtend={6:+0.000;-0.000} UpperOffset={7:+0.000;-0.000} ArmDownBias={8:+0.000;-0.000}",
                    sourceClipPath, outAssetPath, oldMin, oldMax, newMin, newMax, lowerExtend, upperOffset, armDownBias));
                string json = "{"
                    + "\"status\":\"ok\""
                    + ",\"clip_path\":\"" + outAssetPath + "\""
                    + ",\"old_min\":" + oldMin.ToString("F4", CultureInfo.InvariantCulture)
                    + ",\"old_max\":" + oldMax.ToString("F4", CultureInfo.InvariantCulture)
                    + ",\"new_min\":" + newMin.ToString("F4", CultureInfo.InvariantCulture)
                    + ",\"new_max\":" + newMax.ToString("F4", CultureInfo.InvariantCulture)
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("FOREARM_RANGE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Repairs corrupted/swapped sub-keyframe Hermite tangents and loop-seam jumps in-place (preserving GUIDs
        /// and exact 30fps keyframe poses) using exact C2 Natural Periodic Cubic Splines + optional 60fps C2 upsampling
        /// with unit-quaternion renormalization for fast sparse clips (e.g. PZ1_Kneel_003/004).
        /// </summary>
        public static void RepairPeriodicLoopTangentsBatch()
        {
            string[] args = Environment.GetCommandLineArgs();
            string defaultClips =
                "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_001.anim;" +
                "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_002.anim;" +
                "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_003.anim;" +
                "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_004.anim;" +
                "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_005_Alt03.anim;" +
                "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_006_Hasami_ArmSqueeze.anim";
            string clipsArg = GetArg(args, "-clips", defaultClips);
            int upsampleMaxKeys = int.TryParse(GetArg(args, "-upsampleMaxKeys", "32"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int umk) ? umk : 32;

            try
            {
                string[] clipPaths = clipsArg.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                int repairedClips = 0;
                int repairedCurvesTotal = 0;
                int closedSeamsTotal = 0;
                int upsampledClips = 0;

                for (int ci = 0; ci < clipPaths.Length; ci++)
                {
                    string path = clipPaths[ci].Trim();
                    if (string.IsNullOrEmpty(path)) continue;

                    AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                    if (clip == null)
                        throw new FileNotFoundException("AnimationClip not found: " + path);

                    EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                    if (bindings == null || bindings.Length == 0) continue;

                    // Determine uniform key count M (intervals) & duration T from primary curve
                    var curvesByBinding = new Dictionary<EditorCurveBinding, AnimationCurve>(bindings.Length);
                    int primaryN = 0;
                    float clipDur = clip.length;
                    for (int bi = 0; bi < bindings.Length; bi++)
                    {
                        AnimationCurve c = AnimationUtility.GetEditorCurve(clip, bindings[bi]);
                        if (c == null) continue;
                        curvesByBinding[bindings[bi]] = c;
                        if (c.length > primaryN)
                        {
                            primaryN = c.length;
                            if (c.length >= 2)
                                clipDur = c.keys[c.length - 1].time;
                        }
                    }

                    if (primaryN < 4 || clipDur <= 1e-4f) continue;

                    bool doUpsample2x = primaryN <= upsampleMaxKeys;
                    if (doUpsample2x)
                    {
                        clip.frameRate = Mathf.Round(clip.frameRate * 2f);
                        upsampledClips++;
                    }

                    var processedValues = new Dictionary<EditorCurveBinding, float[]>(bindings.Length);
                    var processedStepH = new Dictionary<EditorCurveBinding, float>(bindings.Length);
                    int clipSeamsClosed = 0;
                    int clipCurvesRepaired = 0;

                    for (int bi = 0; bi < bindings.Length; bi++)
                    {
                        EditorCurveBinding b = bindings[bi];
                        if (!curvesByBinding.TryGetValue(b, out AnimationCurve srcCurve) || srcCurve == null)
                            continue;

                        Keyframe[] keys = srcCurve.keys;
                        int n = keys.Length;
                        if (n < 4) continue;

                        int m = n - 1;
                        float dur = keys[m].time - keys[0].time;
                        if (dur <= 1e-4f) continue;
                        float h = dur / m;

                        // Check uniform spacing
                        bool uniform = true;
                        for (int k = 0; k <= m; k++)
                        {
                            if (Mathf.Abs((keys[k].time - keys[0].time) - k * h) > 0.0025f)
                            {
                                uniform = false;
                                break;
                            }
                        }
                        if (!uniform) continue;

                        float[] vals = new float[m + 1];
                        for (int k = 0; k <= m; k++) vals[k] = keys[k].value;

                        // Seamless periodic endpoint closure: pick endpoint closer to periodic neighbor midpoint 0.5*(v[1] + v[m-1])
                        if (Mathf.Abs(vals[m] - vals[0]) > 1e-6f)
                        {
                            float pred = 0.5f * (vals[1] + vals[m - 1]);
                            float closed = (Mathf.Abs(vals[m] - pred) <= Mathf.Abs(vals[0] - pred)) ? vals[m] : vals[0];
                            vals[0] = closed;
                            vals[m] = closed;
                            clipSeamsClosed++;
                        }

                        float[] slopes = SolvePeriodicC2Slopes(vals, m, h);

                        if (doUpsample2x && n == primaryN)
                        {
                            int m2 = m * 2;
                            float h2 = h * 0.5f;
                            float[] vals2 = new float[m2 + 1];
                            for (int k = 0; k < m; k++)
                            {
                                float sNext = slopes[(k + 1) % m];
                                vals2[2 * k] = vals[k];
                                vals2[2 * k + 1] = 0.5f * (vals[k] + vals[k + 1]) + 0.125f * h * (slopes[k] - sNext);
                            }
                            vals2[m2] = vals2[0];
                            processedValues[b] = vals2;
                            processedStepH[b] = h2;
                        }
                        else
                        {
                            processedValues[b] = vals;
                            processedStepH[b] = h;
                        }
                    }

                    // Re-normalize any Humanoid Q curves (RootQ, LeftHandQ, RightHandQ, LeftFootQ, RightFootQ) at every sample
                    string[] qPrefixes = { "RootQ", "LeftHandQ", "RightHandQ", "LeftFootQ", "RightFootQ" };
                    for (int qi = 0; qi < qPrefixes.Length; qi++)
                    {
                        NormalizeQuaternionCurveGroup(bindings, processedValues, qPrefixes[qi]);
                    }

                    // Solve final exact periodic C2 slopes and write clean non-weighted cubic Hermite curves back to clip
                    for (int bi = 0; bi < bindings.Length; bi++)
                    {
                        EditorCurveBinding b = bindings[bi];
                        if (!processedValues.TryGetValue(b, out float[] finalVals)) continue;
                        float hFinal = processedStepH[b];
                        int mFinal = finalVals.Length - 1;
                        float[] finalSlopes = SolvePeriodicC2Slopes(finalVals, mFinal, hFinal);

                        var outKeys = new Keyframe[mFinal + 1];
                        for (int k = 0; k <= mFinal; k++)
                        {
                            float s = finalSlopes[k % mFinal];
                            var kf = new Keyframe(k * hFinal, finalVals[k], s, s)
                            {
                                weightedMode = WeightedMode.None
                            };
                            outKeys[k] = kf;
                        }

                        var outCurve = new AnimationCurve(outKeys);
                        for (int k = 0; k <= mFinal; k++)
                        {
                            AnimationUtility.SetKeyBroken(outCurve, k, false);
                            AnimationUtility.SetKeyLeftTangentMode(outCurve, k, AnimationUtility.TangentMode.Free);
                            AnimationUtility.SetKeyRightTangentMode(outCurve, k, AnimationUtility.TangentMode.Free);
                        }
                        AnimationUtility.SetEditorCurve(clip, b, outCurve);
                        clipCurvesRepaired++;
                    }

                    EditorUtility.SetDirty(clip);
                    repairedClips++;
                    repairedCurvesTotal += clipCurvesRepaired;
                    closedSeamsTotal += clipSeamsClosed;

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "REPAIR_TANGENTS_CLIP: path={0} curves={1} seamsClosed={2} upsampled2x={3} fps={4:F0}",
                        path, clipCurvesRepaired, clipSeamsClosed, doUpsample2x, clip.frameRate));
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RESULT_JSON:{{\"ok\":true,\"repairedClips\":{0},\"repairedCurves\":{1},\"closedSeams\":{2},\"upsampledClips\":{3}}}",
                    repairedClips, repairedCurvesTotal, closedSeamsTotal, upsampledClips));
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("REPAIR_TANGENTS_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private static float[] SolvePeriodicC2Slopes(float[] vals, int m, float h)
        {
            // Solves m[(k-1)%m] + 4*m[k] + m[(k+1)%m] = (3/h)*(vals[(k+1)%m] - vals[(k-1)%m])
            // Strictly diagonally dominant (4 > 2) -> Gauss-Seidel converges by 0.25^iter (30 sweeps < 1e-15).
            double invH3 = 3.0 / Math.Max(1e-7, (double)h);
            var rhs = new double[m];
            var sol = new double[m];
            for (int k = 0; k < m; k++)
            {
                int prev = (k - 1 + m) % m;
                int next = (k + 1) % m;
                rhs[k] = invH3 * ((double)vals[next] - (double)vals[prev]);
                sol[k] = 0.5 * ((double)vals[next] - (double)vals[prev]) / Math.Max(1e-7, (double)h);
            }
            for (int iter = 0; iter < 30; iter++)
            {
                for (int k = 0; k < m; k++)
                {
                    int prev = (k - 1 + m) % m;
                    int next = (k + 1) % m;
                    sol[k] = 0.25 * (rhs[k] - sol[prev] - sol[next]);
                }
            }
            var outSlopes = new float[m];
            for (int k = 0; k < m; k++) outSlopes[k] = (float)sol[k];
            return outSlopes;
        }

        private static void NormalizeQuaternionCurveGroup(
            EditorCurveBinding[] bindings,
            Dictionary<EditorCurveBinding, float[]> valuesMap,
            string prefix)
        {
            EditorCurveBinding bx = default, by = default, bz = default, bw = default;
            bool fx = false, fy = false, fz = false, fw = false;
            for (int i = 0; i < bindings.Length; i++)
            {
                EditorCurveBinding b = bindings[i];
                if (!string.IsNullOrEmpty(b.path) || !valuesMap.ContainsKey(b)) continue;
                if (b.propertyName == prefix + ".x") { bx = b; fx = true; }
                else if (b.propertyName == prefix + ".y") { by = b; fy = true; }
                else if (b.propertyName == prefix + ".z") { bz = b; fz = true; }
                else if (b.propertyName == prefix + ".w") { bw = b; fw = true; }
            }
            if (!fx || !fy || !fz || !fw) return;

            float[] vx = valuesMap[bx], vy = valuesMap[by], vz = valuesMap[bz], vw = valuesMap[bw];
            int len = vx.Length;
            if (vy.Length != len || vz.Length != len || vw.Length != len) return;

            for (int k = 0; k < len; k++)
            {
                // Enforce hemisphere continuity along loop + unit norm
                if (k > 0 && (vx[k] * vx[k - 1] + vy[k] * vy[k - 1] + vz[k] * vz[k - 1] + vw[k] * vw[k - 1]) < 0f)
                {
                    vx[k] = -vx[k]; vy[k] = -vy[k]; vz[k] = -vz[k]; vw[k] = -vw[k];
                }
                float mag = Mathf.Sqrt(vx[k] * vx[k] + vy[k] * vy[k] + vz[k] * vz[k] + vw[k] * vw[k]);
                if (mag > 1e-6f)
                {
                    float inv = 1f / mag;
                    vx[k] *= inv; vy[k] *= inv; vz[k] *= inv; vw[k] *= inv;
                }
            }
            int last = len - 1;
            vx[last] = vx[0]; vy[last] = vy[0]; vz[last] = vz[0]; vw[last] = vw[0];
        }

        private static string GetArg(string[] args, string key, string fallback)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return fallback;
        }
    }
}
